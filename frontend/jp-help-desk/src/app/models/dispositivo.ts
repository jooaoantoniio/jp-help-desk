import { Paginacao, Referencia } from './comum';

/** Computador com o Windows Agent (DispositivoResponse da API). */
export interface Dispositivo {
  id: string;
  hostname: string;
  dominio: string | null;
  sistemaOperacional: string;
  versaoSistema: string;
  /** InstallationType do Windows: "Client", "Server" (Desktop Experience) ou "Server Core". */
  tipoInstalacao: string;
  arquitetura: string;
  versaoAgente: string;
  online: boolean;
  ultimoContatoEm: string | null;
  ultimoIp: string | null;
  registradoEm: string;
  /** false = revogado pelo administrador. */
  ativo: boolean;
  revogadoEm: string | null;
  impressaoDigitalChave: string;
  /** Terminal remoto liberado na própria máquina (trava local do agente; o servidor não altera). */
  terminalRemotoHabilitado: boolean;
  /** Trava local do acesso não assistido liberada no computador (instalador ACESSO_NAO_ASSISTIDO=1). */
  acessoNaoAssistidoHabilitado: boolean;
  /** Sessões do Windows com tela informadas pelo agente conectado (vazio se offline ou agente antigo). */
  sessoesWindows: SessaoWindows[];
  /** Trava local de processos e serviços liberada no computador (instalador GERENCIAMENTO_REMOTO=1). */
  gerenciamentoRemotoHabilitado: boolean;
  /** Trava local da transferência de arquivos liberada no computador (instalador TRANSFERENCIA_ARQUIVOS=1). */
  transferenciaArquivosHabilitado: boolean;
}

/** Sessão do Windows (console ou Área de Trabalho Remota) que o técnico pode escolher no acesso remoto. */
export interface SessaoWindows {
  /** Número da sessão no Windows (o mesmo de query session). */
  id: number;
  /** DOMINIO\usuario; null = tela de login (ninguém conectado). */
  usuario: string | null;
  tipo: 'CONSOLE' | 'RDP';
  /** DESCONECTADA: o usuário saiu sem fazer logoff — não há tela para transmitir. */
  estado: 'ATIVA' | 'DESCONECTADA';
}

export interface DispositivoFiltro extends Paginacao {
  busca?: string;
  online?: boolean;
  /** true = em uso (padrão da API); false = revogados. */
  ativo?: boolean;
}

export interface ResumoDispositivos {
  total: number;
  online: number;
  offline: number;
}

export interface LogAgente {
  id: number;
  nivel: 'WARNING' | 'ERROR' | 'CRITICAL';
  origem: string;
  mensagem: string;
  ocorridoEm: string;
  recebidoEm: string;
}

export interface TokenRegistro {
  id: number;
  descricao: string;
  /** Início do token (ex.: "jpa_ktb5OO"), para identificação. O valor completo só aparece na criação. */
  prefixo: string;
  usosMaximos: number;
  usos: number;
  criadoEm: string;
  expiraEm: string;
  revogadoEm: string | null;
  criadoPor: Referencia;
  valido: boolean;
}

export interface TokenRegistroRequest {
  descricao: string;
  validadeHoras: number;
  usosMaximos: number;
}

export interface TokenRegistroCriado {
  token: string;
  dados: TokenRegistro;
}

export interface EventoAuditoria {
  id: number;
  acao: string;
  usuario: Referencia | null;
  dispositivoId: string | null;
  detalhes: string;
  ip: string | null;
  ocorridoEm: string;
}

/** Rótulos das ações de auditoria (o texto técnico continua disponível na API). */
export const ACAO_AUDITORIA_LABEL: Record<string, string> = {
  TOKEN_REGISTRO_CRIADO: 'Token de instalação criado',
  TOKEN_REGISTRO_REVOGADO: 'Token de instalação revogado',
  DISPOSITIVO_REGISTRADO: 'Computador registrado',
  REGISTRO_RECUSADO: 'Registro recusado',
  DISPOSITIVO_REVOGADO: 'Computador revogado',
  AUTENTICACAO_AGENTE_RECUSADA: 'Autenticação do agente recusada',
  INVENTARIO_SOLICITADO: 'Inventário solicitado',
  COMANDO_SOLICITADO: 'Comando executado (terminal remoto)',
  COMANDO_CANCELADO: 'Comando cancelado',
  COMANDO_NEGADO: 'Comando negado (sem permissão)',
  PERMISSAO_TERMINAL_CONCEDIDA: 'Permissão de terminal concedida',
  PERMISSAO_TERMINAL_REVOGADA: 'Permissão de terminal retirada',
  PERMISSAO_GERENCIAMENTO_CONCEDIDA: 'Permissão de gerenciamento concedida',
  PERMISSAO_GERENCIAMENTO_REVOGADA: 'Permissão de gerenciamento retirada',
  GERENCIAMENTO_NEGADO: 'Ação em processo/serviço negada (sem permissão)',
  PROCESSO_ENCERRADO: 'Processo encerrado',
  SERVICO_INICIADO: 'Serviço iniciado',
  SERVICO_PARADO: 'Serviço parado',
  SERVICO_REINICIADO: 'Serviço reiniciado',
  ACAO_GERENCIAMENTO_FALHOU: 'Ação em processo/serviço não realizada',
  PERMISSAO_TRANSFERENCIA_CONCEDIDA: 'Permissão de transferência de arquivos concedida',
  PERMISSAO_TRANSFERENCIA_REVOGADA: 'Permissão de transferência de arquivos retirada',
  TRANSFERENCIA_NEGADA: 'Transferência de arquivo negada (sem permissão)',
  ARQUIVO_BAIXADO: 'Arquivo baixado do computador',
  ARQUIVO_ENVIADO: 'Arquivo enviado ao computador',
  TRANSFERENCIA_FALHOU: 'Transferência de arquivo não concluída',
};

/** Situação do token para exibição. */
/**
 * Linha de comando da instalação silenciosa (agent/installer/bundle/Bundle.wxs).
 * Token (jpa_ + base64url) e origem (esquema://host[:porta]) não têm espaços nem aspas: dispensam escape.
 */
export function comandoInstalacao(servidor: string, token: string): string {
  return `JpHelpDeskAgentSetup.exe /quiet SERVIDOR_URL=${servidor} TOKEN_REGISTRO=${token}`;
}

export function situacaoToken(token: TokenRegistro, agora = new Date()): 'valido' | 'revogado' | 'esgotado' | 'expirado' {
  if (token.revogadoEm) {
    return 'revogado';
  }
  if (token.usos >= token.usosMaximos) {
    return 'esgotado';
  }
  if (new Date(token.expiraEm) <= agora) {
    return 'expirado';
  }
  return 'valido';
}

/**
 * Tempo decorrido em português curto: "agora", "há 45 s", "há 5 min", "há 3 h", "há 2 dias".
 * Usado para o último contato do agente (o horário exato fica no tooltip).
 */
export function tempoRelativo(iso: string | null, agora = new Date()): string {
  if (!iso) {
    return 'nunca';
  }

  const segundos = Math.max(0, Math.floor((agora.getTime() - new Date(iso).getTime()) / 1000));
  if (segundos < 10) {
    return 'agora';
  }
  if (segundos < 60) {
    return `há ${segundos} s`;
  }
  const minutos = Math.floor(segundos / 60);
  if (minutos < 60) {
    return `há ${minutos} min`;
  }
  const horas = Math.floor(minutos / 60);
  if (horas < 24) {
    return `há ${horas} h`;
  }
  const dias = Math.floor(horas / 24);
  return dias === 1 ? 'há 1 dia' : `há ${dias} dias`;
}
