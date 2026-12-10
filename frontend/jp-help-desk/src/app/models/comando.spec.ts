import { comandoValidoParaShell, duracao, emAndamento, juntarSaidas, proximaSequencia, rotuloStatus, SaidaComando, tomStatus } from './comando';

describe('comando (funções do terminal remoto)', () => {
  const saida = (sequencia: number, texto = `t${sequencia}`): SaidaComando => ({ sequencia, fluxo: 'SAIDA', texto });

  it('considera em andamento só PENDENTE e EXECUTANDO', () => {
    expect(emAndamento('PENDENTE')).toBe(true);
    expect(emAndamento('EXECUTANDO')).toBe(true);
    for (const final of ['CONCLUIDO', 'FALHOU', 'TEMPO_ESGOTADO', 'CANCELADO', 'RECUSADO', 'INTERROMPIDO'] as const) {
      expect(emAndamento(final)).toBe(false);
    }
  });

  it('só dá tom de sucesso para CONCLUIDO com código 0', () => {
    expect(tomStatus({ status: 'CONCLUIDO', codigoSaida: 0 })).toBe('ok');
    expect(tomStatus({ status: 'CONCLUIDO', codigoSaida: 1 })).toBe('erro');
    expect(tomStatus({ status: 'EXECUTANDO', codigoSaida: null })).toBe('andamento');
    expect(tomStatus({ status: 'CANCELADO', codigoSaida: null })).toBe('aviso');
    expect(tomStatus({ status: 'TEMPO_ESGOTADO', codigoSaida: null })).toBe('erro');
  });

  it('mostra o código de saída no rótulo de CONCLUIDO', () => {
    expect(rotuloStatus({ status: 'CONCLUIDO', codigoSaida: 3 })).toBe('Concluído (código 3)');
    expect(rotuloStatus({ status: 'RECUSADO', codigoSaida: null })).toBe('Recusado pelo agente');
  });

  it('junta trechos sem duplicar e em ordem de sequência', () => {
    const juntas = juntarSaidas([saida(0), saida(1)], [saida(1, 'repetido'), saida(3), saida(2)]);

    expect(juntas.map((s) => s.sequencia)).toEqual([0, 1, 2, 3]);
    expect(juntas[1].texto).toBe('t1');
  });

  it('calcula o próximo aPartirDe', () => {
    expect(proximaSequencia([])).toBe(0);
    expect(proximaSequencia([saida(0), saida(4)])).toBe(5);
  });

  it('formata a duração', () => {
    const inicio = '2026-12-10T10:00:00.000Z';
    expect(duracao(null, inicio)).toBe('–');
    expect(duracao(inicio, '2026-12-10T10:00:00.850Z')).toBe('850 ms');
    expect(duracao(inicio, '2026-12-10T10:00:12.400Z')).toBe('12,4 s');
    expect(duracao(inicio, '2026-12-10T10:02:05.000Z')).toBe('2 min 05 s');
  });

  it('recusa várias linhas só no CMD', () => {
    expect(comandoValidoParaShell('CMD', 'ipconfig /all')).toBe(true);
    expect(comandoValidoParaShell('CMD', 'dir\r\nipconfig')).toBe(false);
    expect(comandoValidoParaShell('POWERSHELL', 'Get-Date\nGet-Service')).toBe(true);
  });
});
