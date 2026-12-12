import { Paginacao } from './comum';
import { PerfilUsuario } from './enums';

export interface Usuario {
  id: number;
  nome: string;
  email: string;
  perfil: PerfilUsuario;
  ativo: boolean;
  criadoEm: string;
  atualizadoEm: string | null;
  /** Permissão "Terminal remoto" (concedida por ADMIN a ADMIN/TECNICO). */
  terminalRemoto: boolean;
  /** Pode ver e controlar sem a pergunta ao usuário, nos computadores com a trava local liberada (ADR-018). */
  acessoNaoAssistido: boolean;
  /** Pode encerrar processos e iniciar/parar/reiniciar serviços nos computadores com a trava local liberada (ADR-020). */
  gerenciamentoRemoto: boolean;
  /** Pode ver pastas, baixar e enviar arquivos nos computadores com a trava local liberada (ADR-020). */
  transferenciaArquivos: boolean;
}

export interface UsuarioCreateRequest {
  nome: string;
  email: string;
  senha: string;
  perfil: PerfilUsuario;
}

export interface UsuarioUpdateRequest {
  nome: string;
  email: string;
  perfil: PerfilUsuario;
}

export interface UsuarioFiltro extends Paginacao {
  busca?: string;
  perfil?: PerfilUsuario;
  ativo?: boolean;
}

/** Iniciais para avatar (ex.: "Técnico de Suporte" -> "TS"). */
export function iniciais(nome: string): string {
  const partes = nome.trim().split(/\s+/).filter(Boolean);
  const primeira = partes.at(0)?.[0] ?? '';
  const ultima = partes.length > 1 ? (partes.at(-1)?.[0] ?? '') : '';
  return (primeira + ultima).toUpperCase();
}
