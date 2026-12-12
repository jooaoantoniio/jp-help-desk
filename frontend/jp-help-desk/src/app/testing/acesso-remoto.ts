import { SessaoRemota, SessaoRemotaIniciada, SinalSessao } from '../models/sessao-remota';
import { HubAcessoRemoto } from '../services/acesso-remoto.service';

// Falsos do acesso remoto para os testes (o jsdom não tem WebRTC e não há servidor SignalR).

/** Hub falso: grava as chamadas e deixa o teste disparar mensagens do servidor. */
export class HubFalso implements HubAcessoRemoto {
  readonly chamadas: { metodo: string; args: unknown[] }[] = [];
  readonly handlers = new Map<string, (valor: never) => void>();
  fechar?: (erro?: Error) => void;
  parado = false;
  respostaIniciar: SessaoRemotaIniciada | Error = iniciada();

  on(metodo: string, callback: (valor: never) => void): void {
    this.handlers.set(metodo, callback);
  }
  onclose(callback: (erro?: Error) => void): void {
    this.fechar = callback;
  }
  async start(): Promise<void> {}
  async stop(): Promise<void> {
    this.parado = true;
  }
  async invoke<T>(metodo: string, ...args: unknown[]): Promise<T> {
    this.chamadas.push({ metodo, args });
    if (metodo === 'IniciarSessao') {
      if (this.respostaIniciar instanceof Error) {
        throw this.respostaIniciar;
      }
      return this.respostaIniciar as T;
    }
    return undefined as T;
  }
  emitir(metodo: 'SessaoAtualizada', valor: SessaoRemota): void;
  emitir(metodo: 'Sinal', valor: SinalSessao): void;
  emitir(metodo: string, valor: unknown): void {
    this.handlers.get(metodo)!(valor as never);
  }
  sinaisEnviados(): SinalSessao[] {
    return this.chamadas.filter((c) => c.metodo === 'EnviarSinal').map((c) => c.args[0] as SinalSessao);
  }
}

/** RTCPeerConnection falso (o jsdom não tem WebRTC). */
export class PeerFalso {
  remoteDescription: RTCSessionDescriptionInit | null = null;
  localDescription: RTCSessionDescriptionInit | null = null;
  readonly candidatos: RTCIceCandidateInit[] = [];
  connectionState: RTCPeerConnectionState = 'new';
  fechado = false;
  ontrack: ((e: RTCTrackEvent) => void) | null = null;
  onicecandidate: ((e: RTCPeerConnectionIceEvent) => void) | null = null;
  onconnectionstatechange: (() => void) | null = null;
  ondatachannel: ((e: RTCDataChannelEvent) => void) | null = null;

  /** Simula o agente abrindo um canal de dados. */
  abrirCanal(label: string, aberto = true): CanalFalso {
    const canal = new CanalFalso(label);
    this.ondatachannel!({ channel: canal as unknown as RTCDataChannel } as RTCDataChannelEvent);
    if (aberto) {
      canal.abrir();
    }
    return canal;
  }

  constructor(readonly config: RTCConfiguration) {}

  async setRemoteDescription(d: RTCSessionDescriptionInit): Promise<void> {
    this.remoteDescription = d;
  }
  async createAnswer(): Promise<RTCSessionDescriptionInit> {
    return { type: 'answer', sdp: 'v=0 resposta-do-navegador' };
  }
  async setLocalDescription(d: RTCSessionDescriptionInit): Promise<void> {
    this.localDescription = d;
  }
  async addIceCandidate(c: RTCIceCandidateInit): Promise<void> {
    this.candidatos.push(c);
  }
  close(): void {
    this.fechado = true;
  }
}

/** RTCDataChannel falso: guarda o que o navegador mandou. */
export class CanalFalso {
  readyState: RTCDataChannelState = 'connecting';
  readonly enviadas: string[] = [];
  onopen: (() => void) | null = null;
  onclose: (() => void) | null = null;

  constructor(readonly label: string) {}

  abrir(): void {
    if (this.readyState === 'closed') {
      return; // o navegador já fechou (canal recusado)
    }
    this.readyState = 'open';
    this.onopen?.();
  }
  send(mensagem: string): void {
    if (this.readyState !== 'open') {
      throw new Error('canal fechado');
    }
    this.enviadas.push(mensagem);
  }
  close(): void {
    if (this.readyState !== 'closed') {
      this.readyState = 'closed';
      this.onclose?.();
    }
  }
  /** Mensagens já decodificadas, para comparar. */
  json(): unknown[] {
    return this.enviadas.map((m) => JSON.parse(m));
  }
}

export function sessaoRemota(status: SessaoRemota['status'], extra: Partial<SessaoRemota> = {}): SessaoRemota {
  return {
    id: 's1',
    dispositivoId: 'd1',
    hostname: 'PC-FINANCEIRO',
    modo: 'ASSISTIDO',
    status,
    motivo: 'Chamado #9',
    controle: false,
    controleRetiradoEm: null,
    usuarioLocal: null,
    mensagem: null,
    usuario: { id: 2, nome: 'Técnico' },
    encerradaPor: null,
    solicitadaEm: '2026-12-11T12:00:00Z',
    aceitaEm: null,
    iniciadaEm: null,
    encerradaEm: null,
    ...extra,
  };
}

export function iniciada(servidoresIce: SessaoRemotaIniciada['servidoresIce'] = []): SessaoRemotaIniciada {
  return { sessao: sessaoRemota('SOLICITADA'), servidoresIce };
}

