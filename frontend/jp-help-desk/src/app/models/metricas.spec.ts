import {
  AreaGrafico,
  caminhoSvg,
  formatarPercentual,
  idadeMedicao,
  marcasTempo,
  PontoMetrica,
  pontoMaisProximo,
  posicaoY,
  trechos,
} from './metricas';

describe('metricas', () => {
  const area: AreaGrafico = { x: 0, y: 0, largura: 100, altura: 100 };
  const inicio = Date.parse('2026-12-13T10:00:00Z');

  function ponto(minuto: number, cpu: number, disco: number | null = 50): PontoMetrica {
    return {
      em: new Date(inicio + minuto * 60_000).toISOString(),
      amostras: 1,
      cpuMedia: cpu,
      cpuMaxima: cpu,
      memoriaMedia: 40,
      memoriaMaxima: 40,
      discoMaximo: disco,
    };
  }

  it('formata percentuais sem depender do locale', () => {
    expect(formatarPercentual(35.56)).toBe('35,6%');
    expect(formatarPercentual(40)).toBe('40%');
    expect(formatarPercentual(null)).toBe('—');
  });

  it('a escala vertical vai de 100% no topo a 0% embaixo, sem sair da área', () => {
    expect(posicaoY(100, area)).toBe(0);
    expect(posicaoY(0, area)).toBe(100);
    expect(posicaoY(150, area)).toBe(0);
  });

  it('corta a linha onde faltam medições e onde o valor não veio', () => {
    const pontos = [ponto(0, 10), ponto(1, 20), ponto(2, 30, null), ponto(10, 40), ponto(11, 50)];
    const fim = inicio + 12 * 60_000;

    const cpu = trechos(pontos, (p) => p.cpuMedia, inicio, fim, 1, area);
    const disco = trechos(pontos, (p) => p.discoMaximo, inicio, fim, 1, area);

    expect(cpu.map((t) => t.length)).toEqual([3, 2]); // buraco entre os minutos 2 e 10
    expect(disco.map((t) => t.length)).toEqual([2, 2]); // sem valor no minuto 2
    expect(caminhoSvg(cpu[1])).toMatch(/^M[\d.]+ 60\.0 L[\d.]+ 50\.0$/);
  });

  it('marca o eixo do tempo em horários redondos', () => {
    const marcas = marcasTempo(inicio + 7 * 60_000, inicio + 67 * 60_000, '1h');

    expect(marcas).toHaveLength(4);
    expect(marcas.every((m) => new Date(m.ms).getMinutes() % 15 === 0)).toBe(true);
    expect(marcas[0].rotulo).toMatch(/^\d{2}:15$/);
  });

  it('acha o ponto mais próximo do ponteiro', () => {
    const pontos = [ponto(0, 10), ponto(15, 20), ponto(30, 30)];

    expect(pontoMaisProximo(pontos, inicio + 20 * 60_000, 15)?.cpuMedia).toBe(20);
    expect(pontoMaisProximo([], inicio, 15)).toBeNull();
  });

  it('descreve a idade da última medição', () => {
    const agora = Date.parse('2026-12-13T12:00:00Z');

    expect(idadeMedicao('2026-12-13T11:59:30Z', agora)).toBe('agora');
    expect(idadeMedicao('2026-12-13T11:55:00Z', agora)).toBe('há 5 min');
    expect(idadeMedicao('2026-12-13T09:00:00Z', agora)).toBe('há 3 h');
    expect(idadeMedicao('2026-12-12T12:00:00Z', agora)).toBe('há 1 dia');
  });
});
