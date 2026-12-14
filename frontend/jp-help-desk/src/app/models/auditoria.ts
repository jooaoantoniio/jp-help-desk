import { Paginacao, Referencia } from './comum';

/** Um evento da trilha de auditoria do Remote Management. */
export interface EventoAuditoria {
  id: number;
  /** Código técnico (ex.: SERVICO_PARADO). */
  acao: string;
  /** Rótulo em português, vindo da API (ex.: "Serviço parado"). */
  acaoDescricao: string;
  /** null: foi o agente ou o próprio sistema (alertas). */
  usuario: Referencia | null;
  dispositivoId: string | null;
  /** null com dispositivoId preenchido: o registro do computador foi apagado. */
  hostname: string | null;
  detalhes: string;
  ip: string | null;
  ocorridoEm: string;
}

export interface AcaoAuditoria {
  codigo: string;
  rotulo: string;
  grupo: string;
}

export interface DispositivoAuditado {
  id: string;
  hostname: string | null;
  ativo: boolean;
}

/** Valores possíveis dos filtros (GET api/dispositivos/auditoria/opcoes). */
export interface OpcoesAuditoria {
  acoes: AcaoAuditoria[];
  grupos: string[];
  usuarios: Referencia[];
  dispositivos: DispositivoAuditado[];
}

/** Filtros aceitos pela API (a tela e a exportação usam os mesmos). */
export interface AuditoriaFiltro extends Paginacao {
  dispositivoId?: string;
  usuarioId?: number;
  semUsuario?: boolean;
  acao?: string;
  grupo?: string;
  de?: string;
  ate?: string;
  texto?: string;
}

/** Limite de linhas da exportação CSV (ConsultaAuditoriaService.MaximoExportacao na API). */
export const MAXIMO_EXPORTACAO = 10_000;

/** Nome do computador para exibição: o Id curto quando o registro foi apagado. */
export function nomeComputador(evento: Pick<EventoAuditoria, 'dispositivoId' | 'hostname'>): string {
  if (!evento.dispositivoId) {
    return '–';
  }
  return evento.hostname ?? `${evento.dispositivoId.slice(0, 8)}… (apagado)`;
}
