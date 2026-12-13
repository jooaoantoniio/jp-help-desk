/** Alertas dos computadores e chamados automáticos (Remote Management, Fase 5d — ADR-020). */
import { StatusChamado } from './enums';

export type TipoAlerta = 'OFFLINE' | 'CPU' | 'MEMORIA' | 'DISCO' | 'SERVICO';

export interface RegraAlerta {
  tipo: TipoAlerta;
  ativa: boolean;
  /** Percentual que dispara (CPU, MEMORIA e DISCO); null nos outros. */
  limitePercentual: number | null;
  duracaoMinutos: number;
  duracaoMinimaMinutos: number;
  duracaoMaximaMinutos: number;
  atualizadaEm: string | null;
  atualizadaPor: string | null;
}

export interface AtualizarRegraAlerta {
  ativa: boolean;
  limitePercentual: number | null;
  duracaoMinutos: number;
}

export interface Alerta {
  id: number;
  dispositivoId: string;
  hostname: string;
  tipo: TipoAlerta;
  /** Nome do serviço (alertas SERVICO). */
  servico: string | null;
  descricao: string;
  abertoEm: string;
  /** null = aberto. */
  resolvidoEm: string | null;
  resolucao: string | null;
  chamadoId: number | null;
  statusChamado: StatusChamado | null;
}

export interface Alertas {
  abertos: Alerta[];
  /** Os 50 resolvidos mais recentes. */
  resolvidos: Alerta[];
}

export interface ServicoMonitorado {
  id: number;
  nome: string;
  nomeExibicao: string;
  criadoEm: string;
  criadoPor: string;
  /** EM_EXECUCAO, PARADO... ou NAO_ENCONTRADO; null antes da primeira leitura. */
  ultimoEstado: string | null;
  verificadoEm: string | null;
  paradoDesde: string | null;
}

export const LIMITE_PERCENTUAL_MINIMO = 50;
export const LIMITE_PERCENTUAL_MAXIMO = 99;
export const MAXIMO_SERVICOS_MONITORADOS = 20;

/** Ordem de exibição das regras. */
export const TIPOS_ALERTA: readonly TipoAlerta[] = ['OFFLINE', 'CPU', 'MEMORIA', 'DISCO', 'SERVICO'];

const ROTULO: Record<TipoAlerta, string> = {
  OFFLINE: 'Computador offline',
  CPU: 'CPU alta',
  MEMORIA: 'Memória alta',
  DISCO: 'Disco cheio',
  SERVICO: 'Serviço parado',
};

const ICONE: Record<TipoAlerta, string> = {
  OFFLINE: 'cloud_off',
  CPU: 'memory',
  MEMORIA: 'developer_board',
  DISCO: 'storage',
  SERVICO: 'settings_suggest',
};

export function rotuloTipoAlerta(tipo: TipoAlerta): string {
  return ROTULO[tipo];
}

export function iconeTipoAlerta(tipo: TipoAlerta): string {
  return ICONE[tipo];
}

export function temLimite(tipo: TipoAlerta): boolean {
  return tipo === 'CPU' || tipo === 'MEMORIA' || tipo === 'DISCO';
}

/** Regra em uma frase: "Dispara com CPU acima de 90% por 10 minutos." */
export function descreverRegra(regra: Pick<RegraAlerta, 'tipo' | 'ativa' | 'limitePercentual' | 'duracaoMinutos'>): string {
  if (!regra.ativa) {
    return 'Desligada: não dispara.';
  }
  const tempo = `${regra.duracaoMinutos} ${regra.duracaoMinutos === 1 ? 'minuto' : 'minutos'}`;
  switch (regra.tipo) {
    case 'OFFLINE':
      return `Dispara quando o computador fica sem contato por ${tempo}.`;
    case 'SERVICO':
      return `Dispara quando um serviço monitorado fica fora de execução por ${tempo}.`;
    default: {
      const recurso = regra.tipo === 'CPU' ? 'a CPU' : regra.tipo === 'MEMORIA' ? 'a memória' : 'o disco mais cheio';
      return `Dispara quando ${recurso} fica acima de ${regra.limitePercentual}% por ${tempo}; normaliza após o mesmo tempo abaixo.`;
    }
  }
}

/** Mensagem do primeiro problema da edição, ou null se pode salvar (a API confere de novo). */
export function validarRegra(regra: RegraAlerta, edicao: AtualizarRegraAlerta): string | null {
  const duracao = edicao.duracaoMinutos;
  if (!Number.isInteger(duracao) || duracao < regra.duracaoMinimaMinutos || duracao > regra.duracaoMaximaMinutos) {
    return `A duração deve ficar entre ${regra.duracaoMinimaMinutos} e ${regra.duracaoMaximaMinutos} minutos.`;
  }
  if (temLimite(regra.tipo)) {
    const limite = edicao.limitePercentual;
    if (limite === null || !Number.isInteger(limite) || limite < LIMITE_PERCENTUAL_MINIMO || limite > LIMITE_PERCENTUAL_MAXIMO) {
      return `O limite deve ficar entre ${LIMITE_PERCENTUAL_MINIMO}% e ${LIMITE_PERCENTUAL_MAXIMO}%.`;
    }
  }
  return null;
}

/** A edição muda algo na regra? */
export function regraAlterada(regra: RegraAlerta, edicao: AtualizarRegraAlerta): boolean {
  return (
    regra.ativa !== edicao.ativa ||
    regra.duracaoMinutos !== edicao.duracaoMinutos ||
    (temLimite(regra.tipo) && regra.limitePercentual !== edicao.limitePercentual)
  );
}

const ESTADO_MONITORADO: Record<string, string> = {
  EM_EXECUCAO: 'Em execução',
  PARADO: 'Parado',
  INICIANDO: 'Iniciando',
  PARANDO: 'Parando',
  CONTINUANDO: 'Continuando',
  PAUSANDO: 'Pausando',
  PAUSADO: 'Pausado',
  NAO_ENCONTRADO: 'Não encontrado',
};

export function rotuloEstadoMonitorado(estado: string | null): string {
  return estado === null ? 'Ainda não lido' : (ESTADO_MONITORADO[estado] ?? estado);
}

/** "ok" (rodando), "problema" (fora de execução) ou "neutro" (ainda não lido). */
export function tomEstadoMonitorado(estado: string | null): 'ok' | 'problema' | 'neutro' {
  return estado === null ? 'neutro' : estado === 'EM_EXECUCAO' ? 'ok' : 'problema';
}
