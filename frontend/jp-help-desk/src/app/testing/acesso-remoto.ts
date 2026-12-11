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

export function sessaoRemota(status: SessaoRemota['status'], extra: Partial<SessaoRemota> = {}): SessaoRemota {
  return {
    id: 's1',
    dispositivoId: 'd1',
    hostname: 'PC-FINANCEIRO',
    modo: 'ASSISTIDO',
    status,
    motivo: 'Chamado #9',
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

