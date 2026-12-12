/** Processos e serviços de um computador (Remote Management, Fase 5 — ADR-020). */

export interface Processo {
  pid: number;
  nome: string;
  /** Sessão do Windows (0 = serviços). */
  sessaoId: number;
  /** DOMINIO\usuario; null quando o Windows não informa. */
  usuario: string | null;
  memoriaBytes: number;
  /** Uso de CPU medido em ~1 s (0 a 100, todos os núcleos). */
  cpuPercentual: number;
  /** Hora de início; enviada de volta ao encerrar (o agente confere se ainda é o mesmo processo). */
  iniciadoEm: string | null;
}

export type EstadoServico = 'PARADO' | 'INICIANDO' | 'PARANDO' | 'EM_EXECUCAO' | 'CONTINUANDO' | 'PAUSANDO' | 'PAUSADO';
export type InicializacaoServico = 'AUTOMATICA' | 'MANUAL' | 'DESABILITADA' | 'BOOT' | 'SISTEMA';
export type AcaoServico = 'INICIAR' | 'PARAR' | 'REINICIAR';

export interface Servico {
  /** Nome interno (ex.: Spooler), usado nas ações. */
  nome: string;
  nomeExibicao: string;
  estado: EstadoServico;
  inicializacao: InicializacaoServico;
  /** false = o próprio Windows não deixa parar. */
  podeParar: boolean;
}

export interface ListaProcessos {
  lidaEm: string;
  processos: Processo[];
}

export interface ListaServicos {
  lidaEm: string;
  servicos: Servico[];
}

export interface ResultadoAcaoGerenciamento {
  /** false = o computador recusou ou o Windows não fez (motivo em mensagem). */
  sucesso: boolean;
  mensagem: string;
  estadoServico: EstadoServico | null;
}

export const MOTIVO_MINIMO_GERENCIAMENTO = 5;
export const MOTIVO_MAXIMO_GERENCIAMENTO = 500;

export type OrdemProcessos = 'cpu' | 'memoria' | 'nome';

const ESTADO_LABEL: Record<EstadoServico, string> = {
  PARADO: 'Parado',
  INICIANDO: 'Iniciando',
  PARANDO: 'Parando',
  EM_EXECUCAO: 'Em execução',
  CONTINUANDO: 'Continuando',
  PAUSANDO: 'Pausando',
  PAUSADO: 'Pausado',
};

const INICIALIZACAO_LABEL: Record<InicializacaoServico, string> = {
  AUTOMATICA: 'Automática',
  MANUAL: 'Manual',
  DESABILITADA: 'Desabilitada',
  BOOT: 'Boot',
  SISTEMA: 'Sistema',
};

export function rotuloEstadoServico(estado: EstadoServico): string {
  return ESTADO_LABEL[estado] ?? estado;
}

export function rotuloInicializacao(inicializacao: InicializacaoServico): string {
  return INICIALIZACAO_LABEL[inicializacao] ?? inicializacao;
}

/** Tom do selo de estado: verde em execução, cinza parado, amarelo em transição. */
export function tomEstadoServico(estado: EstadoServico): 'ok' | 'neutro' | 'transicao' {
  return estado === 'EM_EXECUCAO' ? 'ok' : estado === 'PARADO' ? 'neutro' : 'transicao';
}

/** Memória em MB (ou GB acima de 1024 MB), com vírgula decimal. */
export function formatarMemoria(bytes: number): string {
  const mb = bytes / (1024 * 1024);
  return mb >= 1024 ? `${(mb / 1024).toFixed(1).replace('.', ',')} GB` : `${mb.toFixed(mb < 10 ? 1 : 0).replace('.', ',')} MB`;
}

/** CPU com uma casa e vírgula decimal (ex.: "25,0%"). */
export function formatarCpu(percentual: number): string {
  return `${percentual.toFixed(1).replace('.', ',')}%`;
}

function normalizar(texto: string): string {
  return texto.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase();
}

/** Filtra por nome, PID ou usuário e ordena (CPU e memória: maior primeiro; nome: alfabética). */
export function filtrarProcessos(processos: readonly Processo[], busca: string, ordem: OrdemProcessos): Processo[] {
  const termo = normalizar(busca.trim());
  const filtrados = termo
    ? processos.filter(
        (p) => normalizar(p.nome).includes(termo) || String(p.pid) === termo || normalizar(p.usuario ?? '').includes(termo),
      )
    : [...processos];
  const porNome = (a: Processo, b: Processo) => a.nome.localeCompare(b.nome, 'pt-BR', { sensitivity: 'base' }) || a.pid - b.pid;
  return filtrados.sort((a, b) =>
    ordem === 'cpu'
      ? b.cpuPercentual - a.cpuPercentual || porNome(a, b)
      : ordem === 'memoria'
        ? b.memoriaBytes - a.memoriaBytes || porNome(a, b)
        : porNome(a, b),
  );
}

/** Filtra por nome interno ou de exibição; opcionalmente só os em execução. */
export function filtrarServicos(servicos: readonly Servico[], busca: string, soEmExecucao: boolean): Servico[] {
  const termo = normalizar(busca.trim());
  return servicos.filter(
    (s) =>
      (!soEmExecucao || s.estado === 'EM_EXECUCAO') &&
      (!termo || normalizar(s.nome).includes(termo) || normalizar(s.nomeExibicao).includes(termo)),
  );
}

/** Ações que fazem sentido no estado atual (o agente confere de novo). */
export function acoesPossiveis(servico: Servico): AcaoServico[] {
  if (servico.estado === 'PARADO') {
    return servico.inicializacao === 'DESABILITADA' ? [] : ['INICIAR'];
  }
  if (servico.estado === 'EM_EXECUCAO') {
    return servico.podeParar ? ['PARAR', 'REINICIAR'] : [];
  }
  return [];
}

export const ROTULO_ACAO_SERVICO: Record<AcaoServico, string> = {
  INICIAR: 'Iniciar',
  PARAR: 'Parar',
  REINICIAR: 'Reiniciar',
};
