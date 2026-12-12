import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting, TestRequest } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ComandoComSaida, ComandoRemoto } from '../../models/comando';
import { ResultadoPaginado } from '../../models/comum';
import { Dispositivo } from '../../models/dispositivo';
import { Usuario } from '../../models/usuario';
import { salvarSessao } from '../../testing/sessao';
import { INTERVALO_SAIDA_MS, TerminalDispositivo } from './terminal-dispositivo';

describe('TerminalDispositivo', () => {
  const base = '/api/dispositivos/d1/comandos';

  const tecnico: Usuario = {
    id: 2,
    nome: 'Técnico',
    email: 'tecnico@jphelpdesk.com',
    perfil: 'TECNICO',
    ativo: true,
    criadoEm: '2026-10-07T00:00:00Z',
    atualizadoEm: null,
    terminalRemoto: true,
    acessoNaoAssistido: false,
    gerenciamentoRemoto: false,
    transferenciaArquivos: false,
  };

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
    ultimoContatoEm: '2026-12-10T12:00:00Z',
    ultimoIp: '10.0.0.5',
    registradoEm: '2026-12-01T12:00:00Z',
    ativo: true,
    revogadoEm: null,
    impressaoDigitalChave: 'AB'.repeat(32),
    terminalRemotoHabilitado: true,
    acessoNaoAssistidoHabilitado: false,
    gerenciamentoRemotoHabilitado: false,
    transferenciaArquivosHabilitado: false,
    sessoesWindows: [],
  };

  const comando: ComandoRemoto = {
    id: 'c1',
    dispositivoId: 'd1',
    shell: 'POWERSHELL',
    comando: 'Get-Date',
    motivo: 'Chamado #1',
    timeoutSegundos: 60,
    status: 'PENDENTE',
    codigoSaida: null,
    mensagem: null,
    saidaTruncada: false,
    usuario: { id: 2, nome: 'Técnico' },
    canceladoPor: null,
    solicitadoEm: '2026-12-10T12:00:00Z',
    iniciadoEm: null,
    finalizadoEm: null,
  };

  const pagina = (itens: ComandoRemoto[]): ResultadoPaginado<ComandoRemoto> => ({
    itens,
    pagina: 1,
    tamanhoPagina: 10,
    totalItens: itens.length,
    totalPaginas: 1,
  });

  const ehHistorico = (r: { method: string; url: string }) => r.method === 'GET' && r.url === base;
  const ehDetalhe = (r: { method: string; url: string }) => r.method === 'GET' && r.url === `${base}/c1`;

  /** Abre a aba com a sessão do usuário e responde ao /me e ao histórico. */
  async function abrir(opcoes: { usuario?: Usuario; me?: Usuario; d?: Dispositivo; historico?: ComandoRemoto[] } = {}) {
    const usuario = opcoes.usuario ?? tecnico;
    salvarSessao(30, usuario);
    TestBed.configureTestingModule({
      imports: [TerminalDispositivo],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const fixture = TestBed.createComponent(TerminalDispositivo);
    fixture.componentRef.setInput('dispositivo', opcoes.d ?? dispositivo);
    const http = TestBed.inject(HttpTestingController);
    TestBed.tick();

    http.expectOne('/api/auth/me').flush(opcoes.me ?? usuario);
    TestBed.tick();
    // Se o /me revogou a permissão, o rxResource cancela o pedido do histórico feito com a sessão salva:
    // só responde os que continuam abertos.
    http.match(ehHistorico).filter((r) => !r.cancelled).forEach((r) => r.flush(pagina(opcoes.historico ?? [])));
    await fixture.whenStable();
    fixture.detectChanges();
    return { fixture, http, html: fixture.nativeElement as HTMLElement };
  }

  function preencher(html: HTMLElement, texto: string, motivo: string) {
    const area = html.querySelector<HTMLTextAreaElement>('[data-testid=comando]')!;
    area.value = texto;
    area.dispatchEvent(new Event('input'));
    const campo = html.querySelector<HTMLInputElement>('[data-testid=motivo]')!;
    campo.value = motivo;
    campo.dispatchEvent(new Event('input'));
  }

  const botaoExecutar = (html: HTMLElement) => html.querySelector<HTMLButtonElement>('[data-testid=executar]')!;

  beforeEach(() => localStorage.clear());
  afterEach(() => {
    vi.useRealTimers();
    localStorage.clear();
  });

  it('não mostra nada nem chama o histórico sem a permissão', async () => {
    const { html, http } = await abrir({ usuario: { ...tecnico, terminalRemoto: false } });

    expect(html.querySelector('[data-testid=sem-permissao]')).not.toBeNull();
    expect(html.querySelector('[data-testid=comando]')).toBeNull();
    http.expectNone(ehHistorico);
  });

  it('usa a permissão atual da API, não a do login (revogada depois)', async () => {
    const { html, http } = await abrir({ me: { ...tecnico, terminalRemoto: false } });

    expect(html.querySelector('[data-testid=sem-permissao]')).not.toBeNull();
    http.expectNone(ehHistorico); // nenhum pedido novo de histórico depois da revogação
  });

  it('ADMIN sem a permissão vê o histórico mas não executa', async () => {
    const admin: Usuario = { ...tecnico, id: 1, perfil: 'ADMIN', terminalRemoto: false };
    const { html } = await abrir({ usuario: admin, historico: [{ ...comando, status: 'CONCLUIDO', codigoSaida: 0 }] });

    expect(html.querySelector('[data-testid=so-leitura]')).not.toBeNull();
    expect(html.querySelector('[data-testid=comando]')).toBeNull();
    expect(html.querySelectorAll('[data-testid=item-historico]')).toHaveLength(1);
  });

  it('avisa quando o terminal não foi liberado no computador', async () => {
    const { html } = await abrir({ d: { ...dispositivo, terminalRemotoHabilitado: false } });

    expect(html.querySelector('[data-testid=terminal-bloqueado]')).not.toBeNull();
    expect(html.querySelector('[data-testid=comando]')).toBeNull();
  });

  it('só habilita Executar com comando, motivo de 5+ caracteres e computador online', async () => {
    const { fixture, html } = await abrir();
    expect(botaoExecutar(html).disabled).toBe(true);

    preencher(html, 'Get-Date', 'abc');
    fixture.detectChanges();
    expect(botaoExecutar(html).disabled).toBe(true);

    preencher(html, 'Get-Date', 'Chamado #1');
    fixture.detectChanges();
    expect(botaoExecutar(html).disabled).toBe(false);

    TestBed.resetTestingModule();
    const offline = await abrir({ d: { ...dispositivo, online: false } });
    preencher(offline.html, 'Get-Date', 'Chamado #1');
    offline.fixture.detectChanges();
    expect(botaoExecutar(offline.html).disabled).toBe(true);
    expect(offline.html.querySelector('[data-testid=offline]')).not.toBeNull();
  });

  it('recusa várias linhas no CMD', async () => {
    const { fixture, html } = await abrir();
    html.querySelector<HTMLInputElement>('[data-testid=shell-CMD]')!.dispatchEvent(new Event('change'));
    preencher(html, 'dir\nipconfig', 'Chamado #1');
    fixture.detectChanges();

    expect(botaoExecutar(html).disabled).toBe(true);
  });

  it('executa, mostra a saída ao vivo só com os trechos novos e para quando termina', async () => {
    const { fixture, http, html } = await abrir();
    vi.useFakeTimers();

    html.querySelector<HTMLSelectElement>('[data-testid=timeout]')!.value = '120';
    html.querySelector<HTMLSelectElement>('[data-testid=timeout]')!.dispatchEvent(new Event('change'));
    preencher(html, '  Get-Date  ', 'Chamado #1');
    fixture.detectChanges();
    botaoExecutar(html).click();

    const envio = http.expectOne({ method: 'POST', url: base });
    expect(envio.request.body).toEqual({ shell: 'POWERSHELL', comando: 'Get-Date', motivo: 'Chamado #1', timeoutSegundos: 120 });
    envio.flush(comando, { status: 202, statusText: 'Accepted' });
    http.match(ehHistorico).forEach((r) => r.flush(pagina([comando])));

    // 1ª consulta (imediata): executando, com um trecho.
    await vi.advanceTimersByTimeAsync(0);
    let consulta: TestRequest = http.expectOne(ehDetalhe);
    expect(consulta.request.params.get('aPartirDe')).toBe('0');
    consulta.flush({
      comando: { ...comando, status: 'EXECUTANDO', iniciadoEm: '2026-12-10T12:00:01Z' },
      saidas: [{ sequencia: 0, fluxo: 'SAIDA', texto: 'quarta-feira\n' }],
    } satisfies ComandoComSaida);
    fixture.detectChanges();
    expect(html.querySelector('[data-testid=status]')!.textContent).toContain('Executando');
    expect(html.querySelector('[data-testid=cancelar]')).not.toBeNull();
    expect(botaoExecutar(html).disabled).toBe(true); // um comando por vez

    // 2ª consulta: pede só a partir da sequência 1 e recebe o fim.
    await vi.advanceTimersByTimeAsync(INTERVALO_SAIDA_MS);
    consulta = http.expectOne(ehDetalhe);
    expect(consulta.request.params.get('aPartirDe')).toBe('1');
    consulta.flush({
      comando: { ...comando, status: 'CONCLUIDO', codigoSaida: 0, iniciadoEm: '2026-12-10T12:00:01Z', finalizadoEm: '2026-12-10T12:00:02Z' },
      saidas: [{ sequencia: 1, fluxo: 'ERRO', texto: 'aviso' }],
    } satisfies ComandoComSaida);
    http.match(ehHistorico).forEach((r) => r.flush(pagina([comando])));
    fixture.detectChanges();

    expect(html.querySelector('[data-testid=saida]')!.textContent).toBe('quarta-feira\naviso');
    expect(html.querySelector('[data-testid=saida] .console__erro')!.textContent).toBe('aviso');
    expect(html.querySelector('[data-testid=status]')!.textContent).toContain('Concluído (código 0)');
    expect(html.querySelector('[data-testid=cancelar]')).toBeNull();

    // Terminou: não consulta mais.
    await vi.advanceTimersByTimeAsync(INTERVALO_SAIDA_MS * 3);
    http.expectNone(ehDetalhe);
  });

  it('cancela o comando em andamento', async () => {
    const { fixture, http, html } = await abrir({ historico: [{ ...comando, status: 'EXECUTANDO' }] });
    vi.useFakeTimers();

    html.querySelector<HTMLButtonElement>('[data-testid=item-historico]')!.click();
    await vi.advanceTimersByTimeAsync(0);
    http.expectOne(ehDetalhe).flush({ comando: { ...comando, status: 'EXECUTANDO' }, saidas: [] });
    fixture.detectChanges();

    html.querySelector<HTMLButtonElement>('[data-testid=cancelar]')!.click();
    http.expectOne({ method: 'POST', url: `${base}/c1/cancelamento` }).flush(comando, { status: 202, statusText: 'Accepted' });

    await vi.advanceTimersByTimeAsync(INTERVALO_SAIDA_MS);
    http.expectOne(ehDetalhe).flush({
      comando: { ...comando, status: 'CANCELADO', canceladoPor: { id: 2, nome: 'Técnico' } },
      saidas: [],
    });
    http.match(ehHistorico).forEach((r) => r.flush(pagina([])));
    fixture.detectChanges();

    expect(html.querySelector('[data-testid=status]')!.textContent).toContain('Cancelado');
    expect(html.textContent).toContain('cancelado por Técnico');
  });

  it('mostra o motivo quando a API recusa (ex.: outro comando em andamento)', async () => {
    const { fixture, http, html } = await abrir();
    preencher(html, 'Get-Date', 'Chamado #1');
    fixture.detectChanges();
    botaoExecutar(html).click();

    http
      .expectOne({ method: 'POST', url: base })
      .flush({ title: 'Conflito', status: 409, detail: 'Já existe um comando em andamento neste dispositivo.' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();

    expect(html.querySelector('[data-testid=erro-envio]')!.textContent).toContain('Já existe um comando em andamento');
    expect(botaoExecutar(html).disabled).toBe(false);
  });
});
