import {
  descreverRegra,
  RegraAlerta,
  regraAlterada,
  rotuloEstadoMonitorado,
  tomEstadoMonitorado,
  validarRegra,
} from './alertas';

describe('alertas (modelo)', () => {
  const cpu: RegraAlerta = {
    tipo: 'CPU', ativa: true, limitePercentual: 90, duracaoMinutos: 10,
    duracaoMinimaMinutos: 1, duracaoMaximaMinutos: 60, atualizadaEm: null, atualizadaPor: null,
  };
  const offline: RegraAlerta = { ...cpu, tipo: 'OFFLINE', limitePercentual: null, duracaoMinimaMinutos: 2, duracaoMaximaMinutos: 1440 };

  it('descreve a regra em uma frase', () => {
    expect(descreverRegra(cpu)).toBe('Dispara quando a CPU fica acima de 90% por 10 minutos; normaliza após o mesmo tempo abaixo.');
    expect(descreverRegra({ ...cpu, tipo: 'DISCO' })).toContain('o disco mais cheio fica acima de 90%');
    expect(descreverRegra({ ...offline, duracaoMinutos: 1 })).toBe('Dispara quando o computador fica sem contato por 1 minuto.');
    expect(descreverRegra({ ...cpu, tipo: 'SERVICO' })).toContain('serviço monitorado fica fora de execução por 10 minutos');
    expect(descreverRegra({ ...cpu, ativa: false })).toBe('Desligada: não dispara.');
  });

  it('valida limite e duração pelas faixas de cada tipo', () => {
    expect(validarRegra(cpu, { ativa: true, limitePercentual: 85, duracaoMinutos: 5 })).toBeNull();
    expect(validarRegra(cpu, { ativa: true, limitePercentual: 40, duracaoMinutos: 5 })).toContain('entre 50% e 99%');
    expect(validarRegra(cpu, { ativa: true, limitePercentual: NaN, duracaoMinutos: 5 })).toContain('limite');
    expect(validarRegra(cpu, { ativa: true, limitePercentual: 90, duracaoMinutos: 61 })).toContain('entre 1 e 60 minutos');
    expect(validarRegra(cpu, { ativa: true, limitePercentual: 90, duracaoMinutos: 2.5 })).toContain('duração');
    // Offline não tem limite: o campo é ignorado.
    expect(validarRegra(offline, { ativa: true, limitePercentual: null, duracaoMinutos: 30 })).toBeNull();
    expect(validarRegra(offline, { ativa: true, limitePercentual: null, duracaoMinutos: 1 })).toContain('entre 2 e 1440');
  });

  it('só considera alterada quando algo muda', () => {
    expect(regraAlterada(cpu, { ativa: true, limitePercentual: 90, duracaoMinutos: 10 })).toBe(false);
    expect(regraAlterada(cpu, { ativa: false, limitePercentual: 90, duracaoMinutos: 10 })).toBe(true);
    expect(regraAlterada(cpu, { ativa: true, limitePercentual: 91, duracaoMinutos: 10 })).toBe(true);
    expect(regraAlterada(offline, { ativa: true, limitePercentual: 80, duracaoMinutos: 10 })).toBe(false);
  });

  it('estado do serviço monitorado', () => {
    expect(rotuloEstadoMonitorado(null)).toBe('Ainda não lido');
    expect(rotuloEstadoMonitorado('NAO_ENCONTRADO')).toBe('Não encontrado');
    expect(tomEstadoMonitorado('EM_EXECUCAO')).toBe('ok');
    expect(tomEstadoMonitorado('PARADO')).toBe('problema');
    expect(tomEstadoMonitorado(null)).toBe('neutro');
  });
});
