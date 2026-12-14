import { convertToParamMap } from '@angular/router';
import {
  contarFiltrosAuditoria,
  filtroAuditoriaParaApi,
  filtroAuditoriaParaUrl,
  lerFiltroAuditoria,
  TAMANHO_PAGINA_AUDITORIA,
} from './filtro-auditoria';

describe('filtro-auditoria', () => {
  it('sem nada na URL: sem filtros, página 1 de 20', () => {
    const filtro = lerFiltroAuditoria(convertToParamMap({}));

    expect(filtro).toEqual({
      texto: '', dispositivoId: null, usuario: null, grupo: null, acao: null, de: '', ate: '',
      pagina: 1, tamanhoPagina: TAMANHO_PAGINA_AUDITORIA,
    });
    expect(contarFiltrosAuditoria(filtro)).toBe(0);
  });

  it('lê "sem usuário", descarta números e datas inválidos', () => {
    expect(lerFiltroAuditoria(convertToParamMap({ usuario: 'sem' })).usuario).toBe('sem');
    expect(lerFiltroAuditoria(convertToParamMap({ usuario: '7' })).usuario).toBe(7);
    expect(lerFiltroAuditoria(convertToParamMap({ usuario: 'x' })).usuario).toBeNull();

    const filtro = lerFiltroAuditoria(convertToParamMap({ de: '10/01/2026', ate: '2026-01-31', pagina: '-2' }));
    expect(filtro.de).toBe('');
    expect(filtro.ate).toBe('2026-01-31');
    expect(filtro.pagina).toBe(1);
  });

  it('URL curta e ida e volta sem perda', () => {
    const original = lerFiltroAuditoria(convertToParamMap({
      texto: 'spooler', dispositivoId: 'abc', usuario: 'sem', grupo: 'Alertas', acao: 'ALERTA_ABERTO', de: '2026-01-01', pagina: '3',
    }));

    expect(filtroAuditoriaParaUrl({ ...original, texto: '  spooler  ' })).toEqual({
      texto: 'spooler', dispositivoId: 'abc', usuario: 'sem', grupo: 'Alertas', acao: 'ALERTA_ABERTO', de: '2026-01-01', pagina: 3,
    });
    expect(lerFiltroAuditoria(convertToParamMap(filtroAuditoriaParaUrl(original)))).toEqual(original);
    expect(contarFiltrosAuditoria(original)).toBe(6);
  });

  it('para a API: usuário vira usuarioId ou semUsuario e as datas cobrem o dia inteiro no fuso local', () => {
    const base = lerFiltroAuditoria(convertToParamMap({ de: '2026-01-10', ate: '2026-01-10' }));

    const api = filtroAuditoriaParaApi({ ...base, usuario: 4 });
    expect(api.usuarioId).toBe(4);
    expect(api.semUsuario).toBeUndefined();
    expect(api.de).toBe(new Date(2026, 0, 10, 0, 0, 0, 0).toISOString());
    expect(api.ate).toBe(new Date(2026, 0, 10, 23, 59, 59, 999).toISOString());

    const sem = filtroAuditoriaParaApi({ ...base, usuario: 'sem' });
    expect(sem.usuarioId).toBeUndefined();
    expect(sem.semUsuario).toBe(true);
  });
});
