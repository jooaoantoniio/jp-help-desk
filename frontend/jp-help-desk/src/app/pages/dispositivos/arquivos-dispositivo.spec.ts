import { HttpEventType, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Pasta } from '../../models/arquivos';
import { Dispositivo } from '../../models/dispositivo';
import { Usuario } from '../../models/usuario';
import { SALVAR_ARQUIVO } from '../../services/arquivos.service';
import { salvarSessao, usuarioTeste } from '../../testing/sessao';
import { ArquivosDispositivo } from './arquivos-dispositivo';

describe('ArquivosDispositivo', () => {
  const base = '/api/dispositivos/d1/arquivos';

  const tecnico: Usuario = { ...usuarioTeste, id: 2, perfil: 'TECNICO', transferenciaArquivos: true };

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
    gerenciamentoRemotoHabilitado: false,
    transferenciaArquivosHabilitado: true,
    sessoesWindows: [],
  };

  const unidades: Pasta = { caminho: '', itens: [{ nome: 'C:\\', pasta: true, tamanhoBytes: null, modificadoEm: null }], itensOmitidos: 0 };

  const users: Pasta = {
    caminho: 'C:\\Users\\ana',
    itens: [
      { nome: 'Documentos', pasta: true, tamanhoBytes: null, modificadoEm: '2026-12-10T10:00:00Z' },
      { nome: 'relatório.xlsx', pasta: false, tamanhoBytes: 2048, modificadoEm: '2026-12-11T10:00:00Z' },
    ],
    itensOmitidos: 0,
  };

  const salvos: { conteudo: Blob; nome: string }[] = [];

  async function abrir(opcoes: { usuario?: Usuario; d?: Dispositivo; listar?: boolean } = {}) {
    const usuario = opcoes.usuario ?? tecnico;
    salvarSessao(30, usuario);
    TestBed.configureTestingModule({
      imports: [ArquivosDispositivo],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: SALVAR_ARQUIVO, useValue: (conteudo: Blob, nome: string) => salvos.push({ conteudo, nome }) },
      ],
    });
    const fixture = TestBed.createComponent(ArquivosDispositivo);
    fixture.componentRef.setInput('dispositivo', opcoes.d ?? dispositivo);
    const http = TestBed.inject(HttpTestingController);
    TestBed.tick();
    http.expectOne('/api/auth/me').flush(usuario);
    if (opcoes.listar !== false) {
      http.expectOne(base).flush(unidades);
    }
    await fixture.whenStable();
    fixture.detectChanges();
    return { fixture, http, html: fixture.nativeElement as HTMLElement };
  }

  /** Abre C:\Users\ana pelo "Ir para". */
  async function irParaAna(ctx: Awaited<ReturnType<typeof abrir>>) {
    digitar(ctx.html, 'ir-caminho', 'C:\\Users\\ana');
    ctx.fixture.detectChanges();
    ctx.html.querySelector<HTMLButtonElement>('[data-testid=ir]')!.click();
    TestBed.tick();
    ctx.http.expectOne((r) => r.url === base && r.params.get('caminho') === 'C:\\Users\\ana').flush(users);
    await ctx.fixture.whenStable();
    ctx.fixture.detectChanges();
  }

  const linhas = (html: HTMLElement) =>
    [...html.querySelectorAll('[data-testid=tabela-arquivos] tbody tr')].map((tr) => tr.textContent!.replace(/\s+/g, ' ').trim());

  function digitar(html: HTMLElement, testid: string, valor: string) {
    const campo = html.querySelector<HTMLInputElement>(`[data-testid=${testid}]`)!;
    campo.value = valor;
    campo.dispatchEvent(new Event('input'));
  }

  beforeEach(() => {
    localStorage.clear();
    salvos.length = 0;
  });
  afterEach(() => localStorage.clear());

  it('sem a permissão não lê nada do computador', async () => {
    const { html, http } = await abrir({ usuario: { ...tecnico, transferenciaArquivos: false }, listar: false });

    expect(html.querySelector('[data-testid=sem-permissao]')).not.toBeNull();
    http.expectNone(base);
  });

  it('com a trava da máquina bloqueada explica como liberar', async () => {
    const { html, http } = await abrir({ d: { ...dispositivo, transferenciaArquivosHabilitado: false }, listar: false });

    expect(html.querySelector('[data-testid=transferencia-bloqueada]')!.textContent).toContain('TRANSFERENCIA_ARQUIVOS=1');
    http.expectNone(base);
  });

  it('offline não lê nada', async () => {
    const { html, http } = await abrir({ d: { ...dispositivo, online: false }, listar: false });

    expect(html.querySelector('[data-testid=offline]')).not.toBeNull();
    http.expectNone(base);
  });

  it('começa pelas unidades, entra na pasta e a trilha volta', async () => {
    const ctx = await abrir();
    const { html, http, fixture } = ctx;

    expect(linhas(html)[0]).toContain('C:\\');
    expect(html.querySelector<HTMLButtonElement>('[data-testid=enviar]')!.disabled).toBe(true); // na raiz não há onde gravar

    // A barra invertida do nome atrapalha o seletor CSS: procura pelo atributo.
    [...html.querySelectorAll<HTMLButtonElement>('[data-testid^=abrir-]')].find((b) => b.dataset['testid'] === 'abrir-C:\\')!.click();
    TestBed.tick();
    http.expectOne((r) => r.url === base && r.params.get('caminho') === 'C:\\').flush({ caminho: 'C:\\', itens: [], itensOmitidos: 0 });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(html.querySelector('[data-testid=trilha]')!.textContent).toContain('Este computador');
    expect(linhas(html)[0]).toContain('Pasta vazia');

    await irParaAna(ctx);
    expect(linhas(html)).toHaveLength(2);
    expect(linhas(html)[1]).toContain('2,0 KB');

    [...html.querySelectorAll<HTMLButtonElement>('.trilha__parte')].find((b) => b.textContent!.trim() === 'Users')!.click();
    TestBed.tick();
    http.expectOne((r) => r.url === base && r.params.get('caminho') === 'C:\\Users').flush({ caminho: 'C:\\Users', itens: [], itensOmitidos: 0 });
  });

  it('baixar pede motivo, mostra o progresso e entrega o arquivo ao navegador', async () => {
    const ctx = await abrir();
    const { html, http, fixture } = ctx;
    await irParaAna(ctx);

    html.querySelector<HTMLButtonElement>('[data-testid="baixar-relatório.xlsx"]')!.click();
    fixture.detectChanges();
    expect(html.querySelector('[data-testid=confirmacao-titulo]')!.textContent).toContain('relatório.xlsx');
    expect(html.querySelector<HTMLButtonElement>('[data-testid=confirmar]')!.disabled).toBe(true);

    digitar(html, 'motivo', 'Chamado #9: planilha');
    fixture.detectChanges();
    html.querySelector<HTMLButtonElement>('[data-testid=confirmar]')!.click();

    const pedido = http.expectOne(`${base}/download`);
    expect(pedido.request.body).toEqual({ caminho: 'C:\\Users\\ana\\relatório.xlsx', motivo: 'Chamado #9: planilha' });
    pedido.event({ type: HttpEventType.DownloadProgress, loaded: 1024, total: 2048 });
    fixture.detectChanges();
    expect(html.querySelector('[data-testid=progresso]')).not.toBeNull();
    expect(html.textContent).toContain('50%');

    pedido.flush(new Blob([new Uint8Array(2048)]));
    fixture.detectChanges();
    expect(salvos).toHaveLength(1);
    expect(salvos[0].nome).toBe('relatório.xlsx');
    expect(html.querySelector('[data-testid=sucesso]')!.textContent).toContain('Baixado: relatório.xlsx');
    expect(html.querySelector('[data-testid=confirmacao]')).toBeNull();
  });

  it('erro do download (corpo em Blob) mostra o motivo da API', async () => {
    const ctx = await abrir();
    const { html, http, fixture } = ctx;
    await irParaAna(ctx);

    html.querySelector<HTMLButtonElement>('[data-testid="baixar-relatório.xlsx"]')!.click();
    fixture.detectChanges();
    digitar(html, 'motivo', 'Chamado #9: planilha');
    fixture.detectChanges();
    html.querySelector<HTMLButtonElement>('[data-testid=confirmar]')!.click();

    const problema = new Blob([JSON.stringify({ status: 409, detail: 'Esta pasta é protegida pelo agente.' })], { type: 'application/problem+json' });
    http.expectOne(`${base}/download`).flush(problema, { status: 409, statusText: 'Conflict' });
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(html.querySelector('[data-testid=erro-copia]')!.textContent).toContain('protegida');
    });
    expect(salvos).toHaveLength(0);
  });

  it('enviar manda o arquivo cru para a pasta aberta e mostra o SHA-256', async () => {
    const ctx = await abrir();
    const { html, http, fixture } = ctx;
    await irParaAna(ctx);

    const arquivo = new File(['olá'], 'nota fiscal.pdf', { type: 'application/pdf' });
    escolher(html, arquivo);
    fixture.detectChanges();
    expect(html.querySelector('[data-testid=confirmacao-titulo]')!.textContent).toContain('nota fiscal.pdf');

    digitar(html, 'motivo', 'Enviar nota para o usuário');
    fixture.detectChanges();
    html.querySelector<HTMLButtonElement>('[data-testid=confirmar]')!.click();

    const pedido = http.expectOne((r) => r.url === `${base}/envio`);
    expect(pedido.request.params.get('pasta')).toBe('C:\\Users\\ana');
    expect(pedido.request.params.get('nome')).toBe('nota fiscal.pdf');
    expect(pedido.request.params.get('motivo')).toBe('Enviar nota para o usuário');
    expect(pedido.request.headers.get('Content-Type')).toBe('application/octet-stream');
    expect(pedido.request.body).toBe(arquivo);
    pedido.flush({ caminho: 'C:\\Users\\ana\\nota fiscal.pdf', tamanhoBytes: 4, sha256: 'ab'.repeat(32) });
    fixture.detectChanges();

    expect(html.querySelector('[data-testid=sucesso]')!.textContent).toContain('ab'.repeat(32));
    // A pasta é lida de novo para mostrar o arquivo novo.
    http.expectOne((r) => r.url === base && r.params.get('caminho') === 'C:\\Users\\ana');
  });

  it('arquivo acima de 100 MB é recusado antes de enviar', async () => {
    const ctx = await abrir();
    const { html, http, fixture } = ctx;
    await irParaAna(ctx);

    const grande = new File(['x'], 'grande.iso');
    Object.defineProperty(grande, 'size', { value: 100 * 1024 * 1024 + 1 });
    escolher(html, grande);
    fixture.detectChanges();

    expect(html.querySelector('[data-testid=erro-copia]')!.textContent).toContain('limite é 100 MB');
    expect(html.querySelector('[data-testid=confirmacao]')).toBeNull();
    http.expectNone(`${base}/envio`);
  });

  function escolher(html: HTMLElement, arquivo: File) {
    const seletor = html.querySelector<HTMLInputElement>('[data-testid=seletor]')!;
    Object.defineProperty(seletor, 'files', { value: [arquivo], configurable: true });
    seletor.dispatchEvent(new Event('change'));
  }
});
