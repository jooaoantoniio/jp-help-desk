import { situacaoToken, tempoRelativo, TokenRegistro } from './dispositivo';

describe('tempoRelativo', () => {
  const agora = new Date('2026-12-09T12:00:00Z');
  const antes = (segundos: number) => new Date(agora.getTime() - segundos * 1000).toISOString();

  it.each([
    [null, 'nunca'],
    [antes(3), 'agora'],
    [antes(45), 'há 45 s'],
    [antes(5 * 60 + 30), 'há 5 min'],
    [antes(3 * 3600), 'há 3 h'],
    [antes(24 * 3600 + 5), 'há 1 dia'],
    [antes(3 * 86400), 'há 3 dias'],
  ])('%s → %s', (iso, esperado) => {
    expect(tempoRelativo(iso, agora)).toBe(esperado);
  });

  it('relógio do computador adiantado não gera tempo negativo', () => {
    expect(tempoRelativo('2026-12-09T12:05:00Z', agora)).toBe('agora');
  });
});

describe('situacaoToken', () => {
  const base: TokenRegistro = {
    id: 1,
    descricao: 'Filial',
    prefixo: 'jpa_abc123',
    usosMaximos: 2,
    usos: 0,
    criadoEm: '2026-12-09T00:00:00Z',
    expiraEm: '2026-12-10T00:00:00Z',
    revogadoEm: null,
    criadoPor: { id: 1, nome: 'Admin' },
    valido: true,
  };
  const agora = new Date('2026-12-09T12:00:00Z');

  it('revogado tem prioridade sobre esgotado e expirado', () => {
    expect(situacaoToken({ ...base, revogadoEm: '2026-12-09T01:00:00Z', usos: 2, expiraEm: '2026-12-01T00:00:00Z' }, agora)).toBe('revogado');
  });

  it('esgotado quando todos os usos foram consumidos', () => {
    expect(situacaoToken({ ...base, usos: 2 }, agora)).toBe('esgotado');
  });

  it('expirado depois da validade', () => {
    expect(situacaoToken({ ...base, expiraEm: '2026-12-09T11:59:59Z' }, agora)).toBe('expirado');
  });

  it('válido dentro da validade e com usos restantes', () => {
    expect(situacaoToken(base, agora)).toBe('valido');
  });
});
