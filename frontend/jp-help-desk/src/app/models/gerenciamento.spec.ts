import { acoesPossiveis, filtrarProcessos, filtrarServicos, formatarCpu, formatarMemoria, Processo, Servico, tomEstadoServico } from './gerenciamento';

describe('gerenciamento (processos e serviços)', () => {
  const processo = (pid: number, nome: string, cpu: number, memoriaMb: number, usuario: string | null = null): Processo => ({
    pid,
    nome,
    sessaoId: 1,
    usuario,
    memoriaBytes: memoriaMb * 1024 * 1024,
    cpuPercentual: cpu,
    iniciadoEm: null,
  });

  const servico = (nome: string, exibicao: string, estado: Servico['estado'], extras: Partial<Servico> = {}): Servico => ({
    nome,
    nomeExibicao: exibicao,
    estado,
    inicializacao: 'MANUAL',
    podeParar: true,
    ...extras,
  });

  const lista = [processo(10, 'chrome.exe', 2, 900), processo(20, 'Excel.exe', 30, 300, 'EMPRESA\\joão'), processo(5, 'chrome.exe', 2, 100)];

  it('ordena por CPU, memória ou nome (empate pelo nome e PID)', () => {
    expect(filtrarProcessos(lista, '', 'cpu').map((p) => p.pid)).toEqual([20, 5, 10]);
    expect(filtrarProcessos(lista, '', 'memoria').map((p) => p.pid)).toEqual([10, 20, 5]);
    expect(filtrarProcessos(lista, '', 'nome').map((p) => p.pid)).toEqual([5, 10, 20]);
  });

  it('filtra por nome, PID exato ou usuário, sem acento nem caixa', () => {
    expect(filtrarProcessos(lista, 'CHROME', 'nome').map((p) => p.pid)).toEqual([5, 10]);
    expect(filtrarProcessos(lista, '20', 'nome').map((p) => p.pid)).toEqual([20]);
    expect(filtrarProcessos(lista, 'joao', 'nome').map((p) => p.pid)).toEqual([20]);
    expect(filtrarProcessos(lista, '2', 'nome')).toEqual([]); // PID é comparação exata
  });

  it('não altera a lista recebida', () => {
    const copia = [...lista];
    filtrarProcessos(lista, '', 'cpu');
    expect(lista).toEqual(copia);
  });

  it('filtra serviços por nome interno ou de exibição e por estado', () => {
    const servicos = [servico('Spooler', 'Spooler de Impressão', 'EM_EXECUCAO'), servico('W32Time', 'Horário do Windows', 'PARADO')];

    expect(filtrarServicos(servicos, 'impressao', false).map((s) => s.nome)).toEqual(['Spooler']);
    expect(filtrarServicos(servicos, 'w32', false).map((s) => s.nome)).toEqual(['W32Time']);
    expect(filtrarServicos(servicos, '', true).map((s) => s.nome)).toEqual(['Spooler']);
  });

  it('oferece só as ações que fazem sentido no estado', () => {
    expect(acoesPossiveis(servico('A', 'A', 'PARADO'))).toEqual(['INICIAR']);
    expect(acoesPossiveis(servico('A', 'A', 'PARADO', { inicializacao: 'DESABILITADA' }))).toEqual([]);
    expect(acoesPossiveis(servico('A', 'A', 'EM_EXECUCAO'))).toEqual(['PARAR', 'REINICIAR']);
    expect(acoesPossiveis(servico('A', 'A', 'EM_EXECUCAO', { podeParar: false }))).toEqual([]);
    expect(acoesPossiveis(servico('A', 'A', 'PARANDO'))).toEqual([]);
  });

  it('formata memória e tom do estado', () => {
    expect(formatarMemoria(5.25 * 1024 * 1024)).toBe('5,3 MB');
    expect(formatarMemoria(300 * 1024 * 1024)).toBe('300 MB');
    expect(formatarMemoria(1536 * 1024 * 1024)).toBe('1,5 GB');
    expect(formatarCpu(25)).toBe('25,0%');
    expect(formatarCpu(0.04)).toBe('0,0%');
    expect(tomEstadoServico('EM_EXECUCAO')).toBe('ok');
    expect(tomEstadoServico('PARADO')).toBe('neutro');
    expect(tomEstadoServico('INICIANDO')).toBe('transicao');
  });
});
