import { HttpClient } from '@angular/common/http';
import { computed, inject, Injectable, InjectionToken, signal } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { Paginacao, ResultadoPaginado } from '../models/comum';
import { CANAL_ENTRADA } from '../models/entrada-remota';
import {
  paraIceServers,
  SessaoRemota,
  SessaoRemotaIniciada,
  sessaoEmAndamento,
  SinalSessao,
} from '../models/sessao-remota';
import { AuthService } from './auth.service';
import { paraHttpParams } from './http-params';

/** O que a sessão usa da conexão SignalR (os testes trocam por uma falsa). */
export interface HubAcessoRemoto {
  on(metodo: 'SessaoAtualizada', callback: (sessao: SessaoRemota) => void): void;
  on(metodo: 'Sinal', callback: (sinal: SinalSessao) => void): void;
  onclose(callback: (erro?: Error) => void): void;
  start(): Promise<void>;
  stop(): Promise<void>;
  invoke<T = unknown>(metodo: string, ...args: unknown[]): Promise<T>;
}

export const ROTA_HUB_ACESSO_REMOTO = '/hubs/acesso-remoto';

/**
 * Cria a conexão com o hub. O cliente SignalR (@microsoft/signalr) só é baixado quando alguém abre a aba
 * "Acesso remoto" — fica fora do bundle inicial.
 */
export const CRIAR_HUB_ACESSO_REMOTO = new InjectionToken<(token: () => string) => Promise<HubAcessoRemoto>>(
  'CRIAR_HUB_ACESSO_REMOTO',
  {
    factory: () => async (token) => {
      const signalR = await import('@microsoft/signalr');
      return new signalR.HubConnectionBuilder()
        // Só WebSocket, como o servidor. O token vai em ?access_token= (o navegador não manda cabeçalho no WebSocket).
        .withUrl(ROTA_HUB_ACESSO_REMOTO, {
          accessTokenFactory: token,
          transport: signalR.HttpTransportType.WebSockets,
          skipNegotiation: true,
        })
        .configureLogging(signalR.LogLevel.Warning)
        .build() as unknown as HubAcessoRemoto;
    },
  },
);

export const CRIAR_PEER = new InjectionToken<(config: RTCConfiguration) => RTCPeerConnection>('CRIAR_PEER', {
  factory: () => (config) => new RTCPeerConnection(config),
});

/** Em que ponto a tela do técnico está (a situação da sessão em si vem do servidor em `sessao`). */
export type EtapaAcessoRemoto = 'parada' | 'abrindo' | 'em-andamento' | 'terminada';

/**
 * Uma sessão de acesso remoto vista pelo navegador do técnico (Remote Management, Fase 4):
 * pede a sessão pelo hub, responde à oferta WebRTC do agente, troca candidatos ICE e expõe o vídeo recebido.
 * O vídeo vem direto do computador (DTLS-SRTP), não passa pela API. Com controle, o agente abre também o canal de
 * dados "entrada", por onde vão o mouse e o teclado do técnico (o navegador nunca cria canais).
 */
export class SessaoAcessoRemoto {
  readonly etapa = signal<EtapaAcessoRemoto>('parada');
  readonly sessao = signal<SessaoRemota | null>(null);
  readonly video = signal<MediaStream | null>(null);
  readonly erro = signal<string | null>(null);

  /** Canal "entrada" aberto pelo agente (só existe em sessão com controle). */
  private readonly canalAberto = signal(false);

  /** Mouse e teclado do técnico valem agora: sessão ativa com controle, não retirado, e canal aberto. */
  readonly controlando = computed(() => {
    const s = this.sessao();
    return s !== null && s.status === 'ATIVA' && s.controle && !s.controleRetiradoEm && this.canalAberto();
  });

  private hub: HubAcessoRemoto | null = null;
  private peer: RTCPeerConnection | null = null;
  private canal: RTCDataChannel | null = null;
  private candidatosPendentes: RTCIceCandidateInit[] = [];
  private descartada = false;

  constructor(
    private readonly criarHub: (token: () => string) => Promise<HubAcessoRemoto>,
    private readonly criarPeer: (config: RTCConfiguration) => RTCPeerConnection,
    private readonly token: () => string,
  ) {}

  /** @param sessaoWindows Sessão do Windows escolhida (4c); null = o agente escolhe (console ou a única com usuário). */
  async iniciar(dispositivoId: string, motivo: string, controle = false, naoAssistido = false, sessaoWindows: number | null = null): Promise<void> {
    this.erro.set(null);
    this.video.set(null);
    this.sessao.set(null);
    this.etapa.set('abrindo');
    try {
      const hub = await this.garantirHub();
      const iniciada = await hub.invoke<SessaoRemotaIniciada>('IniciarSessao', {
        dispositivoId, motivo: motivo.trim(), controle, naoAssistido, sessaoWindows,
      });
      this.peer = this.novoPeer(iniciada);
      this.aplicarAtualizacao(iniciada.sessao);
    } catch (e) {
      this.falhar(mensagemHub(e));
    }
  }

  /** Manda uma mensagem de mouse/teclado (já no formato do protocolo). Sem controle, não manda nada. */
  enviarEntrada(mensagem: string): boolean {
    const canal = this.canal;
    if (!this.controlando() || canal?.readyState !== 'open') {
      return false;
    }
    canal.send(mensagem);
    return true;
  }

  /** Encerra pelo técnico (o agente fecha o helper e a barra some da tela do usuário). */
  async encerrar(): Promise<void> {
    const sessao = this.sessao();
    if (this.hub && sessao && sessaoEmAndamento(sessao.status)) {
      try {
        await this.hub.invoke('EncerrarSessao', sessao.id);
      } catch {
        // Sem hub, o servidor encerra a sessão quando a conexão cai.
      }
    }
    this.fecharPeer();
  }

  /** Fecha tudo (a aba ou o diálogo foi fechado). Fechar o hub também encerra a sessão no servidor. */
  async descartar(): Promise<void> {
    this.descartada = true;
    this.fecharPeer();
    const hub = this.hub;
    this.hub = null;
    await hub?.stop();
  }

  private async garantirHub(): Promise<HubAcessoRemoto> {
    if (this.hub) {
      return this.hub;
    }
    const hub = await this.criarHub(this.token);
    hub.on('SessaoAtualizada', (sessao) => this.aplicarAtualizacao(sessao));
    hub.on('Sinal', (sinal) => void this.receberSinal(sinal));
    hub.onclose(() => {
      this.hub = null;
      if (!this.descartada && this.etapa() === 'em-andamento') {
        this.falhar('A conexão com o servidor caiu. A sessão foi encerrada.');
      }
    });
    await hub.start();
    this.hub = hub;
    return hub;
  }

  private novoPeer(iniciada: SessaoRemotaIniciada): RTCPeerConnection {
    const sessaoId = iniciada.sessao.id;
    const peer = this.criarPeer({ iceServers: paraIceServers(iniciada.servidoresIce) });
    peer.ontrack = (e) => this.video.set(e.streams[0] ?? new MediaStream([e.track]));
    peer.onicecandidate = (e) => {
      void this.hub?.invoke('EnviarSinal', {
        sessaoId,
        tipo: 'candidate',
        candidato: e.candidate?.candidate ?? '',
        sdpMid: e.candidate?.sdpMid ?? null,
        sdpMLineIndex: e.candidate?.sdpMLineIndex ?? null,
      } satisfies SinalSessao);
    };
    peer.ondatachannel = (e) => {
      const canal = e.channel;
      if (canal.label !== CANAL_ENTRADA || !iniciada.sessao.controle || this.canal) {
        canal.close(); // só o canal de entrada, e só numa sessão que pediu controle
        return;
      }
      this.canal = canal;
      canal.onopen = () => this.canalAberto.set(true);
      canal.onclose = () => {
        if (this.canal === canal) {
          this.canal = null;
          this.canalAberto.set(false);
        }
      };
      if (canal.readyState === 'open') {
        this.canalAberto.set(true);
      }
    };
    peer.onconnectionstatechange = () => {
      if (peer.connectionState === 'failed' && this.etapa() === 'em-andamento') {
        this.erro.set('A conexão de vídeo falhou (rede ou firewall entre você e o computador).');
        void this.encerrar();
      }
    };
    return peer;
  }

  private aplicarAtualizacao(sessao: SessaoRemota): void {
    const atual = this.sessao();
    if (atual && atual.id !== sessao.id) {
      return;
    }
    this.sessao.set(sessao);
    if (sessaoEmAndamento(sessao.status)) {
      this.etapa.set('em-andamento');
    } else {
      this.etapa.set('terminada');
      this.fecharPeer();
    }
  }

  private async receberSinal(sinal: SinalSessao): Promise<void> {
    const peer = this.peer;
    if (!peer || sinal.sessaoId !== this.sessao()?.id) {
      return;
    }

    try {
      if (sinal.tipo === 'offer' && sinal.sdp) {
        await peer.setRemoteDescription({ type: 'offer', sdp: sinal.sdp });
        const resposta = await peer.createAnswer();
        await peer.setLocalDescription(resposta);
        await this.hub?.invoke('EnviarSinal', { sessaoId: sinal.sessaoId, tipo: 'answer', sdp: resposta.sdp } satisfies SinalSessao);
        for (const candidato of this.candidatosPendentes.splice(0)) {
          await peer.addIceCandidate(candidato);
        }
      } else if (sinal.tipo === 'candidate' && sinal.candidato) {
        const candidato: RTCIceCandidateInit = {
          candidate: sinal.candidato,
          sdpMid: sinal.sdpMid ?? null,
          sdpMLineIndex: sinal.sdpMLineIndex ?? null,
        };
        // Candidato antes da oferta (a ordem entre eles não é garantida): guarda até haver descrição remota.
        if (peer.remoteDescription) {
          await peer.addIceCandidate(candidato);
        } else {
          this.candidatosPendentes.push(candidato);
        }
      }
    } catch (e) {
      this.erro.set('Não foi possível negociar o vídeo com o computador: ' + (e instanceof Error ? e.message : String(e)));
      await this.encerrar();
    }
  }

  private falhar(mensagem: string): void {
    this.erro.set(mensagem);
    this.etapa.set('terminada');
    this.fecharPeer();
  }

  private fecharPeer(): void {
    const canal = this.canal;
    this.canal = null;
    this.canalAberto.set(false);
    canal?.close();
    this.peer?.close();
    this.peer = null;
    this.candidatosPendentes = [];
    this.video.set(null);
  }
}

/** Mensagem de HubException ("An unexpected error occurred invoking 'X' on the server. HubException: <texto>"). */
export function mensagemHub(e: unknown): string {
  const texto = e instanceof Error ? e.message : String(e);
  const marcador = 'HubException: ';
  const i = texto.indexOf(marcador);
  if (i >= 0) {
    return texto.slice(i + marcador.length);
  }
  return texto.includes('401') || texto.includes('403')
    ? 'Sem permissão para acesso remoto. Faça login novamente.'
    : 'Não foi possível falar com o servidor de acesso remoto.';
}

@Injectable({ providedIn: 'root' })
export class AcessoRemotoService {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly criarHub = inject(CRIAR_HUB_ACESSO_REMOTO);
  private readonly criarPeer = inject(CRIAR_PEER);

  /** Sessão nova (uma por aba aberta). */
  novaSessao(): SessaoAcessoRemoto {
    return new SessaoAcessoRemoto(this.criarHub, this.criarPeer, () => this.auth.token() ?? '');
  }

  historico(dispositivoId: string, paginacao: Paginacao = {}): Observable<ResultadoPaginado<SessaoRemota>> {
    return this.http.get<ResultadoPaginado<SessaoRemota>>(`${environment.apiUrl}/dispositivos/${dispositivoId}/sessoes-remotas`, {
      params: paraHttpParams(paginacao),
    });
  }
}
