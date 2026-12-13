import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ServicoMonitorado } from '../../models/alertas';
import { Dispositivo } from '../../models/dispositivo';
import { ListaProcessos, ListaServicos } from '../../models/gerenciamento';
import { Usuario } from '../../models/usuario';
import { salvarSessao, usuarioTeste } from '../../testing/sessao';
import { GerenciamentoDispositivo } from './gerenciamento-dispositivo';

describe('GerenciamentoDispositivo', () => {
  const base = '/api/dispositivos/d1';

  const tecnico: Usuario = { ...usuarioTeste, id: 2, perfil: 'TECNICO', gerenciamentoRemoto: true };

  const dispositivo: Dispositivo = {
    id: 'd1',
    hostname: 'PC-FINANCEIRO',
    dominio: null,
    sistemaOperacional: 'Microsoft Windows 11 Pro',
    versaoSistema: '10.0.26100.1',
    tipoInstalacao: 'Client',
    arquitetura: 'X64',
    versaoAgente: '1.0.0',
    online: true,
    ultimoContatoEm: '2026-12-12T12:00:00Z',
    ultimoIp: '10.0.0.5',
    registradoEm: '2026-12-01T12:00:00Z',
    ativo: true,
    revogadoEm: null,
    impressaoDigitalChave: 'AB'.repeat(32),
    terminalRemotoHabilitado: false,
    acessoNaoAssistidoHabilitado: false,
    gerenciamentoRemotoHabilitado: true,
    transferenciaArquivosHabilitado: false,
    sessoesWindows: [],
  };

  const processos: ListaProcessos = {
    lidaEm: '2026-12-12T12:00:00Z',
    processos: [
      { pid: 100, nome: 'notepad.exe', sessaoId: 1, usuario: 'PC\\ana', memoriaBytes: 20 * 1024 * 1024, cpuPercentual: 0.5, iniciadoEm: '2026-12-12T10:00:00Z' },
      { pid: 200, nome: 'excel.exe', sessaoId: 1, usuario: 'PC\\ana', memoriaBytes: 300 * 1024 * 1024, cpuPercentual: 25, iniciadoEm: null },
    ],
  };

  const servicos: ListaServicos = {
    lidaEm: '2026-12-12T12:00:00Z',
    servicos: [
      { nome: 'Spooler', nomeExibicao: 'Spooler de Impressão', estado: 'EM_EXECUCAO', inicializacao: 'AUTOMATICA', podeParar: true },
      { nome: 'W32Time', nomeExibicao: 'Horário do Windows', estado: 'PARADO', inicializacao: 'MANUAL', podeParar: false },
    ],
  };

  async function abrir(opcoes: { usuario?: Usuario; d?: Dispositivo; lista?: ListaProcessos | null } = {}) {
    const usuario = opcoes.usuario ?? tecnico;
    salvarSessao(30, usuario);
    TestBed.configureTestingModule({
      imports: [GerenciamentoDispositivo],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const fixture = TestBed.createComponent(GerenciamentoDispositivo);
    fixture.componentRef.setInput('dispositivo', opcoes.d ?? dispositivo);
    const http = TestBed.inject(HttpTestingController);
    TestBed.tick();
    http.expectOne('/api/auth/me').flush(usuario);
    if (opcoes.lista !== null) {
      http.expectOne(`${base}/processos`).flush(opcoes.lista ?? processos);
    }
    await fixture.whenStable();
    fixture.detectChanges();
    return { fixture, http, html: fixture.nativeElement as HTMLElement };
  }

  const linhas = (html: HTMLElement, tabela: string) =>
    [...html.querySelectorAll(`[data-testid=${tabela}] tbody tr`)].map((tr) => tr.textContent!.replace(/\s+/g, ' ').trim());

  function digitar(html: HTMLElement, testid: string, valor: string) {
    const campo = html.querySelector<HTMLInputElement>(`[data-testid=${testid}]`)!;
    campo.value = valor;
    campo.dispatchEvent(new Event('input'));
  }

  /** A visão de serviços lê a lista do computador e os serviços monitorados (Fase 5d). */
  function responderServicos(http: HttpTestingController, monitorados: ServicoMonitorado[] = []) {
    http.expectOne(`${base}/servicos`).flush(servicos);
    http.expectOne(`${base}/servicos-monitorados`).flush(monitorados);
  }

  beforeEach(() => localStorage.clear());
  afterEach(() => localStorage.clear());

  it('offline não lê nada do computador', async () => {
    const { html, http } = await abrir({ d: { ...dispositivo, online: false }, lista: null });

    expect(html.querySelector('[data-testid=offline]')).not.toBeNull();
    http.expectNone(`${base}/processos`);
  });

  it('mostra os processos por CPU e filtra', async () => {
    const { html, fixture } = await abrir();

    expect(linhas(html, 'tabela-processos')[0]).toContain('excel.exe');
    expect(linhas(html, 'tabela-processos')[0]).toContain('25,0%');
    expect(linhas(html, 'tabela-processos')[1]).toContain('20 MB');

    digitar(html, 'busca', 'NOTE');
    fixture.detectChanges();
    expect(linhas(html, 'tabela-processos')).toHaveLength(1);
    expect(linhas(html, 'tabela-processos')[0]).toContain('notepad.exe');
  });

  it('sem a permissão é só leitura (sem botões de ação)', async () => {
    const { html } = await abrir({ usuario: { ...tecnico, gerenciamentoRemoto: false } });

    expect(html.querySelector('[data-testid=so-leitura]')).not.toBeNull();
    expect(html.querySelector('[data-testid=encerrar-100]')).toBeNull();
  });

  it('com a trava da máquina bloqueada é só leitura e explica como liberar', async () => {
    const { html } = await abrir({ d: { ...dispositivo, gerenciamentoRemotoHabilitado: false } });

    expect(html.querySelector('[data-testid=gerenciamento-bloqueado]')!.textContent).toContain('GERENCIAMENTO_REMOTO=1');
    expect(html.querySelector('[data-testid=encerrar-100]')).toBeNull();
  });

  it('encerrar pede motivo, manda nome e início e mostra o resultado', async () => {
    const { html, http, fixture } = await abrir();

    html.querySelector<HTMLButtonElement>('[data-testid=encerrar-100]')!.click();
    fixture.detectChanges();
    expect(html.querySelector('[data-testid=confirmacao-titulo]')!.textContent).toContain('notepad.exe');
    const confirmar = html.querySelector<HTMLButtonElement>('[data-testid=confirmar]')!;
    expect(confirmar.disabled).toBe(true);

    digitar(html, 'motivo', 'Programa travado');
    fixture.detectChanges();
    expect(confirmar.disabled).toBe(false);
    confirmar.click();

    const pedido = http.expectOne(`${base}/processos/100/encerramento`);
    expect(pedido.request.method).toBe('POST');
    expect(pedido.request.body).toEqual({ nome: 'notepad.exe', iniciadoEm: '2026-12-12T10:00:00Z', motivo: 'Programa travado' });
    pedido.flush({ sucesso: true, mensagem: '"notepad.exe" (100) encerrado.', estadoServico: null });
    TestBed.tick();
    http.expectOne(`${base}/processos`).flush({ ...processos, processos: [processos.processos[1]] });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(html.querySelector('[data-testid=resultado]')!.textContent).toContain('encerrado');
    expect(html.querySelector('[data-testid=confirmacao]')).toBeNull();
    expect(linhas(html, 'tabela-processos')).toHaveLength(1);

    // Trocar para serviços não leva junto o resultado da ação no processo.
    html.querySelector<HTMLInputElement>('[data-testid=visao-servicos]')!.dispatchEvent(new Event('change'));
    TestBed.tick();
    responderServicos(http);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(html.querySelector('[data-testid=resultado]')).toBeNull();
  });

  it('serviços: ações conforme o estado e erro da API aparece', async () => {
    const { html, http, fixture } = await abrir();

    html.querySelector<HTMLInputElement>('[data-testid=visao-servicos]')!.dispatchEvent(new Event('change'));
    TestBed.tick();
    responderServicos(http);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(html.querySelector('[data-testid=parar-Spooler]')).not.toBeNull();
    expect(html.querySelector('[data-testid=reiniciar-Spooler]')).not.toBeNull();
    expect(html.querySelector('[data-testid=iniciar-W32Time]')).not.toBeNull();
    expect(linhas(html, 'tabela-servicos')[0]).toContain('Em execução');

    html.querySelector<HTMLButtonElement>('[data-testid=reiniciar-Spooler]')!.click();
    fixture.detectChanges();
    digitar(html, 'motivo', 'Fila travada');
    fixture.detectChanges();
    html.querySelector<HTMLButtonElement>('[data-testid=confirmar]')!.click();

    const pedido = http.expectOne(`${base}/servicos/Spooler/acoes`);
    expect(pedido.request.body).toEqual({ acao: 'REINICIAR', motivo: 'Fila travada' });
    pedido.flush({ title: 'Sem resposta', detail: 'O computador não respondeu em 75 s.' }, { status: 504, statusText: 'Gateway Timeout' });
    fixture.detectChanges();

    expect(html.querySelector('[data-testid=erro-acao]')!.textContent).toContain('não respondeu');
    expect(html.querySelector('[data-testid=confirmacao]')).not.toBeNull(); // dá para tentar de novo
  });

  it('sino monitora e deixa de monitorar o serviço, sem precisar da permissão de agir', async () => {
    const semPermissao: Usuario = { ...tecnico, gerenciamentoRemoto: false };
    const { html, http, fixture } = await abrir({ usuario: semPermissao });
    const spooler: ServicoMonitorado = {
      id: 7, nome: 'spooler', nomeExibicao: 'Spooler de Impressão', criadoEm: '2026-12-13T10:00:00Z', criadoPor: 'Técnico',
      ultimoEstado: 'EM_EXECUCAO', verificadoEm: '2026-12-13T10:01:00Z', paradoDesde: null,
    };

    html.querySelector<HTMLInputElement>('[data-testid=visao-servicos]')!.dispatchEvent(new Event('change'));
    TestBed.tick();
    responderServicos(http, [spooler]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(html.querySelector('[data-testid=reiniciar-Spooler]')).toBeNull(); // agir exige a permissão
    expect(html.textContent).toContain('1 monitorado (alerta');
    const sinoSpooler = html.querySelector<HTMLButtonElement>('[data-testid=monitorar-Spooler]')!;
    expect(sinoSpooler.getAttribute('aria-pressed')).toBe('true'); // nome sem diferença de maiúsculas
    expect(html.querySelector('[data-testid=monitorar-W32Time]')!.getAttribute('aria-pressed')).toBe('false');

    html.querySelector<HTMLButtonElement>('[data-testid=monitorar-W32Time]')!.click();
    const criar = http.expectOne(`${base}/servicos-monitorados`);
    expect(criar.request.method).toBe('POST');
    expect(criar.request.body).toEqual({ nome: 'W32Time', nomeExibicao: 'Horário do Windows' });
    criar.flush({ ...spooler, id: 8, nome: 'W32Time' });
    TestBed.tick();
    http.expectOne(`${base}/servicos-monitorados`).flush([spooler, { ...spooler, id: 8, nome: 'W32Time' }]);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(html.querySelector('[data-testid=monitorar-W32Time]')!.getAttribute('aria-pressed')).toBe('true');

    sinoSpooler.click();
    const remover = http.expectOne(`${base}/servicos-monitorados/7`);
    expect(remover.request.method).toBe('DELETE');
    remover.flush({ detail: 'Serviço monitorado 7 não encontrado.' }, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();
    expect(html.querySelector('[data-testid=erro-monitorar]')!.textContent).toContain('não encontrado');
  });

  it('erro ao ler a lista aparece no lugar da tabela', async () => {
    salvarSessao(30, tecnico);
    TestBed.configureTestingModule({ imports: [GerenciamentoDispositivo], providers: [provideHttpClient(), provideHttpClientTesting()] });
    const fixture = TestBed.createComponent(GerenciamentoDispositivo);
    fixture.componentRef.setInput('dispositivo', dispositivo);
    const http = TestBed.inject(HttpTestingController);
    TestBed.tick();
    http.expectOne('/api/auth/me').flush(tecnico);
    http.expectOne(`${base}/processos`).flush({ detail: 'O computador está offline.' }, { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).querySelector('[data-testid=erro-lista]')!.textContent).toContain('offline');
  });
});
