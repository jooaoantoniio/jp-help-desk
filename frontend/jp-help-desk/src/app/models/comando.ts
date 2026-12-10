import { Referencia } from './comum';

export type ShellComando = 'POWERSHELL' | 'CMD';

export type StatusComando =
  | 'PENDENTE'
  | 'EXECUTANDO'
  | 'CONCLUIDO'
  | 'FALHOU'
  | 'TEMPO_ESGOTADO'
  | 'CANCELADO'
  | 'RECUSADO'
  | 'INTERROMPIDO';

export type FluxoSaida = 'SAIDA' | 'ERRO';

/** Comando do terminal remoto sem a saída (ComandoResumoResponse da API). */
export interface ComandoRemoto {
  id: string;
  dispositivoId: string;
  shell: ShellComando;
  comando: string;
  motivo: string;
  timeoutSegundos: number;
  status: StatusComando;
  codigoSaida: number | null;
  mensagem: string | null;
  saidaTruncada: boolean;
  usuario: Referencia;
  canceladoPor: Referencia | null;
  solicitadoEm: string;
  iniciadoEm: string | null;
  finalizadoEm: string | null;
}

export interface SaidaComando {
  sequencia: number;
  fluxo: FluxoSaida;
  texto: string;
}

/** Comando com os trechos de saída a partir de "aPartirDe" (leitura incremental). */
export interface ComandoComSaida {
  comando: ComandoRemoto;
  saidas: SaidaComando[];
}

export interface ExecutarComandoRequest {
  shell: ShellComando;
  comando: string;
  motivo: string;
  timeoutSegundos: number;
}

/** Limites iguais aos da API e do agente (LimitesComando). */
export const LIMITES_COMANDO = {
  caracteresComando: 8000,
  motivoMinimo: 5,
  motivoMaximo: 500,
  timeoutPadrao: 60,
} as const;

export const OPCOES_TIMEOUT: readonly { valor: number; rotulo: string }[] = [
  { valor: 30, rotulo: '30 s' },
  { valor: 60, rotulo: '1 min' },
  { valor: 120, rotulo: '2 min' },
  { valor: 300, rotulo: '5 min' },
  { valor: 600, rotulo: '10 min' },
];

export const STATUS_COMANDO_LABEL: Record<StatusComando, string> = {
  PENDENTE: 'Enviado',
  EXECUTANDO: 'Executando',
  CONCLUIDO: 'Concluído',
  FALHOU: 'Falhou',
  TEMPO_ESGOTADO: 'Tempo esgotado',
  CANCELADO: 'Cancelado',
  RECUSADO: 'Recusado pelo agente',
  INTERROMPIDO: 'Interrompido',
};

/** Pendente ou executando: a tela continua consultando e mostra "Cancelar". */
export function emAndamento(status: StatusComando): boolean {
  return status === 'PENDENTE' || status === 'EXECUTANDO';
}

/** Classe visual do status: sucesso só quando terminou sozinho com código 0. */
export function tomStatus(comando: Pick<ComandoRemoto, 'status' | 'codigoSaida'>): 'ok' | 'erro' | 'aviso' | 'andamento' {
  if (emAndamento(comando.status)) {
    return 'andamento';
  }
  if (comando.status === 'CONCLUIDO') {
    return comando.codigoSaida === 0 ? 'ok' : 'erro';
  }
  return comando.status === 'CANCELADO' ? 'aviso' : 'erro';
}

/** Texto do status para a tela, com o código de saída quando houver ("Concluído (código 1)"). */
export function rotuloStatus(comando: Pick<ComandoRemoto, 'status' | 'codigoSaida'>): string {
  const rotulo = STATUS_COMANDO_LABEL[comando.status] ?? comando.status;
  return comando.status === 'CONCLUIDO' && comando.codigoSaida !== null ? `${rotulo} (código ${comando.codigoSaida})` : rotulo;
}

/**
 * Junta trechos novos aos já recebidos, sem duplicar (a mesma sequência pode chegar de novo se duas consultas se
 * cruzarem) e na ordem do agente.
 */
export function juntarSaidas(atuais: readonly SaidaComando[], novas: readonly SaidaComando[]): SaidaComando[] {
  const vistas = new Set(atuais.map((s) => s.sequencia));
  const juntas = [...atuais, ...novas.filter((s) => !vistas.has(s.sequencia))];
  return juntas.sort((a, b) => a.sequencia - b.sequencia);
}

/** Próximo "aPartirDe": a sequência seguinte à última recebida. */
export function proximaSequencia(saidas: readonly SaidaComando[]): number {
  return saidas.length === 0 ? 0 : saidas[saidas.length - 1].sequencia + 1;
}

/** Duração legível entre início e fim ("850 ms", "12,4 s", "2 min 05 s"). */
export function duracao(inicio: string | null, fim: string | null): string {
  if (!inicio || !fim) {
    return '–';
  }
  const ms = Math.max(0, new Date(fim).getTime() - new Date(inicio).getTime());
  if (ms < 1000) {
    return `${ms} ms`;
  }
  if (ms < 60_000) {
    return `${(ms / 1000).toFixed(1).replace('.', ',')} s`;
  }
  const minutos = Math.floor(ms / 60_000);
  const segundos = Math.floor((ms % 60_000) / 1000);
  return `${minutos} min ${segundos.toString().padStart(2, '0')} s`;
}

/** No CMD o comando é de uma linha só (a API recusa várias linhas). */
export function comandoValidoParaShell(shell: ShellComando, comando: string): boolean {
  return shell !== 'CMD' || !/[\r\n]/.test(comando);
}