import { Referencia } from './comum';

/** Situação de uma sessão de acesso remoto (Remote Management, Fase 4). */
export type StatusSessaoRemota =
  | 'SOLICITADA'
  | 'AGUARDANDO_ACEITE'
  | 'CONECTANDO'
  | 'ATIVA'
  | 'RECUSADA'
  | 'ENCERRADA'
  | 'FALHOU'
  | 'INTERROMPIDA';

export interface SessaoRemota {
  id: string;
  dispositivoId: string;
  hostname: string;
  /** ASSISTIDO: o usuário permitiu na hora. NAO_ASSISTIDO: sem pergunta (permissão do técnico + trava local). */
  modo: 'ASSISTIDO' | 'NAO_ASSISTIDO';
  status: StatusSessaoRemota;
  motivo: string;
  /** O técnico pediu "ver e controlar" (mouse e teclado); false = só ver. */
  controle: boolean;
  /** Quando o usuário clicou "Só ver" na barra (o técnico continua vendo, sem mouse e teclado). */
  controleRetiradoEm: string | null;
  usuarioLocal: string | null;
  mensagem: string | null;
  usuario: Referencia;
  encerradaPor: Referencia | null;
  solicitadaEm: string;
  aceitaEm: string | null;
  iniciadaEm: string | null;
  encerradaEm: string | null;
}

export interface ServidorIce {
  urls: string[];
  usuario: string | null;
  credencial: string | null;
}

export interface SessaoRemotaIniciada {
  sessao: SessaoRemota;
  servidoresIce: ServidorIce[];
}

/** Sinalização WebRTC trocada com o agente pelo hub. */
export interface SinalSessao {
  sessaoId: string;
  tipo: 'offer' | 'answer' | 'candidate';
  sdp?: string | null;
  candidato?: string | null;
  sdpMid?: string | null;
  sdpMLineIndex?: number | null;
}

export const LIMITES_SESSAO = { motivoMinimo: 5, motivoMaximo: 500, segundosAceite: 60 } as const;

const ROTULOS: Record<StatusSessaoRemota, string> = {
  SOLICITADA: 'Pedido enviado',
  AGUARDANDO_ACEITE: 'Aguardando o usuário',
  CONECTANDO: 'Conectando',
  ATIVA: 'Ativa',
  RECUSADA: 'Recusada',
  ENCERRADA: 'Encerrada',
  FALHOU: 'Falhou',
  INTERROMPIDA: 'Interrompida',
};

export function rotuloStatusSessao(status: StatusSessaoRemota): string {
  return ROTULOS[status];
}

export function sessaoEmAndamento(status: StatusSessaoRemota): boolean {
  return status === 'SOLICITADA' || status === 'AGUARDANDO_ACEITE' || status === 'CONECTANDO' || status === 'ATIVA';
}

/** Classe do selo (mesmas cores dos outros status do sistema). */
export function tomStatusSessao(status: StatusSessaoRemota): string {
  switch (status) {
    case 'ATIVA':
      return 'status-resolvido';
    case 'ENCERRADA':
      return 'status-fechado';
    case 'RECUSADA':
    case 'FALHOU':
    case 'INTERROMPIDA':
      return 'prioridade-critica';
    default:
      return 'status-em-atendimento';
  }
}

/** Servidores do formato da API para o RTCPeerConnection. */
export function paraIceServers(servidores: ServidorIce[]): RTCIceServer[] {
  return servidores.map((s) => ({
    urls: s.urls,
    ...(s.usuario ? { username: s.usuario } : {}),
    ...(s.credencial ? { credential: s.credencial } : {}),
  }));
}
