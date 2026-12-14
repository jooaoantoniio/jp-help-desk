import { ParamMap, Params } from '@angular/router';
import { AuditoriaFiltro } from '../../models/auditoria';

/**
 * Filtros da tela de auditoria como ficam na URL (fonte da verdade da tela: dá para compartilhar o link de uma
 * investigação ou abrir a tela já filtrada a partir de um computador). Datas no formato do <input type="date">.
 */
export interface FiltroAuditoriaTela {
  texto: string;
  dispositivoId: string | null;
  /** Id de um usuário, 'sem' (agente ou sistema) ou null (todos). */
  usuario: number | 'sem' | null;
  grupo: string | null;
  acao: string | null;
  de: string;
  ate: string;
  pagina: number;
  tamanhoPagina: number;
}

export const TAMANHO_PAGINA_AUDITORIA = 20;

const inteiro = (valor: string | null): number | null => {
  const numero = Number(valor);
  return valor && Number.isInteger(numero) && numero > 0 ? numero : null;
};

const data = (valor: string | null): string => (valor && /^\d{4}-\d{2}-\d{2}$/.test(valor) ? valor : '');

export function lerFiltroAuditoria(params: ParamMap): FiltroAuditoriaTela {
  const usuario = params.get('usuario');
  return {
    texto: params.get('texto') ?? '',
    dispositivoId: params.get('dispositivoId') || null,
    usuario: usuario === 'sem' ? 'sem' : inteiro(usuario),
    grupo: params.get('grupo') || null,
    acao: params.get('acao') || null,
    de: data(params.get('de')),
    ate: data(params.get('ate')),
    pagina: inteiro(params.get('pagina')) ?? 1,
    tamanhoPagina: inteiro(params.get('tamanhoPagina')) ?? TAMANHO_PAGINA_AUDITORIA,
  };
}

/** Query params da URL, sem vazios e sem valores padrão. */
export function filtroAuditoriaParaUrl(filtro: Partial<FiltroAuditoriaTela>): Params {
  const params: Params = {};
  const definir = (chave: string, valor: unknown) => {
    if (valor !== null && valor !== undefined && valor !== '') {
      params[chave] = valor;
    }
  };

  definir('texto', filtro.texto?.trim());
  definir('dispositivoId', filtro.dispositivoId);
  definir('usuario', filtro.usuario);
  definir('grupo', filtro.grupo);
  definir('acao', filtro.acao);
  definir('de', filtro.de);
  definir('ate', filtro.ate);
  if (filtro.pagina && filtro.pagina > 1) definir('pagina', filtro.pagina);
  if (filtro.tamanhoPagina && filtro.tamanhoPagina !== TAMANHO_PAGINA_AUDITORIA) definir('tamanhoPagina', filtro.tamanhoPagina);
  return params;
}

/** Filtro no formato da API: as datas cobrem o dia inteiro no fuso de quem está olhando. */
export function filtroAuditoriaParaApi(filtro: FiltroAuditoriaTela): AuditoriaFiltro {
  return {
    texto: filtro.texto.trim() || undefined,
    dispositivoId: filtro.dispositivoId ?? undefined,
    usuarioId: typeof filtro.usuario === 'number' ? filtro.usuario : undefined,
    semUsuario: filtro.usuario === 'sem' ? true : undefined,
    grupo: filtro.grupo ?? undefined,
    acao: filtro.acao ?? undefined,
    de: filtro.de ? new Date(`${filtro.de}T00:00:00`).toISOString() : undefined,
    ate: filtro.ate ? new Date(`${filtro.ate}T23:59:59.999`).toISOString() : undefined,
    pagina: filtro.pagina,
    tamanhoPagina: filtro.tamanhoPagina,
  };
}

export function contarFiltrosAuditoria(filtro: FiltroAuditoriaTela): number {
  return [filtro.texto, filtro.dispositivoId, filtro.usuario, filtro.grupo, filtro.acao, filtro.de, filtro.ate]
    .filter((v) => v !== null && v !== '').length;
}
