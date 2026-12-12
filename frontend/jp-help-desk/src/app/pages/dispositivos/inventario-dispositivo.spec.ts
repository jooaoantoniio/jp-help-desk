import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Dispositivo } from '../../models/dispositivo';
import { Inventario } from '../../models/inventario';
import { InventarioDispositivo, MAXIMO_PROGRAMAS_EXIBIDOS } from './inventario-dispositivo';

describe('InventarioDispositivo', () => {
  const url = '/api/dispositivos/d1/inventario';

  const dispositivo: Dispositivo = {
    id: 'd1',
    hostname: 'PC-FINANCEIRO',
    dominio: 'empresa.local',
    sistemaOperacional: 'Microsoft Windows 11 Pro',
    versaoSistema: '10.0.26100.1',
    tipoInstalacao: 'Client',
    arquitetura: 'X64',
    versaoAgente: '1.0.0',
    online: true,
    ultimoContatoEm: '2026-12-09T12:00:00Z',
    ultimoIp: '10.0.0.5',
    registradoEm: '2026-12-01T12:00:00Z',
    ativo: true,
    revogadoEm: null,
    impressaoDigitalChave: 'AB'.repeat(32),
    terminalRemotoHabilitado: false,
    acessoNaoAssistidoHabilitado: false,
    gerenciamentoRemotoHabilitado: false,
    transferenciaArquivosHabilitado: false,
    sessoesWindows: [],
  };

  const inventario: Inventario = {
    coletadoEm: '2026-12-09T12:00:00Z',
    recebidoEm: '2026-12-09T12:00:01Z',
    hardware: {
      fabricante: 'Dell Inc.',
      modelo: 'OptiPlex 7090',
      numeroSerie: null,
      processador: 'Intel(R) Core(TM) i7-11700',
      nucleosFisicos: 8,
      processadoresLogicos: 16,
      memoriaTotalBytes: 16 * 1024 ** 3,
    },
    usuarios: [{ usuario: 'EMPRESA\\ana', tipoSessao: 'Remota', ativa: true }],
    discos: [{ modelo: 'Samsung SSD 980', tamanhoBytes: 500_000_000_000, tipoMidia: 'SSD', barramento: 'NVMe' }],
    volumes: [{ letra: 'C:', rotulo: 'Sistema', sistemaArquivos: 'NTFS', tamanhoBytes: 100 * 1024 ** 3, livreBytes: 5 * 1024 ** 3 }],
    redes: [
      { nome: 'Ethernet', descricao: 'Intel', mac: 'AA-BB-CC-DD-EE-FF', ipv4: ['10.0.0.5'], ipv6: [], gateways: ['10.0.0.1'], velocidadeMbps: 1000 },
    ],
    softwares: [
      { nome: '7-Zip 24.08', versao: '24.08', fabricante: 'Igor Pavlov', instaladoEm: '2024-08-11', escopo: 'Máquina', arquitetura: '64 bits' },
      { nome: 'Google Chrome', versao: '131.0', fabricante: 'Google LLC', instaladoEm: null, escopo: 'Máquina', arquitetura: '64 bits' },
    ],
  };

  async function abrir(d: Dispositivo = dispositivo, resposta: Inventario | null = inventario) {
    TestBed.configureTestingModule({
      imports: [InventarioDispositivo],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const fixture = TestBed.createComponent(InventarioDispositivo);
    fixture.componentRef.setInput('dispositivo', d);
    const http = TestBed.inject(HttpTestingController);
    TestBed.tick();
    http.expectOne({ method: 'GET', url }).flush(resposta);
    await fixture.whenStable();
    fixture.detectChanges();
    return { fixture, http, html: fixture.nativeElement as HTMLElement };
  }

  afterEach(() => vi.useRealTimers());

  it('mostra hardware, usuários, armazenamento, rede e programas', async () => {
    const { html } = await abrir();
    const texto = html.textContent!;

    expect(texto).toContain('Dell Inc.');
    expect(texto).toContain('OptiPlex 7090');
    expect(texto).toContain('Não informado'); // número de série ausente
    expect(texto).toContain('8 núcleos, 16 threads');
    expect(texto).toContain('16 GB');
    expect(texto).toContain('EMPRESA\\ana');
    expect(texto).toContain('Área de Trabalho Remota');
    expect(texto).toContain('5 GB livres de 100 GB');
    expect(texto).toContain('Samsung SSD 980');
    expect(texto).toContain('AA-BB-CC-DD-EE-FF');
    expect(html.querySelectorAll('[data-testid=programa]')).toHaveLength(2);
    expect(texto).toContain('11/08/2024');

    // 95% usado: barra em alerta.
    expect(html.querySelector('[data-testid=volume] mat-progress-bar')?.classList).toContain('alerta');
  });

  it('avisa quando o agente ainda não enviou inventário', async () => {
    const { html } = await abrir(dispositivo, null);

    expect(html.querySelector('[data-testid=sem-inventario]')).not.toBeNull();
  });

  it('filtra a lista de programas', async () => {
    const { fixture, html } = await abrir();
    const busca = html.querySelector<HTMLInputElement>('input[type=search]')!;

    busca.value = 'chrome';
    busca.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    const linhas = html.querySelectorAll('[data-testid=programa]');
    expect(linhas).toHaveLength(1);
    expect(linhas[0].textContent).toContain('Google Chrome');
  });

  it(`limita a tabela a ${MAXIMO_PROGRAMAS_EXIBIDOS} programas e orienta a usar o filtro`, async () => {
    const muitos = Array.from({ length: MAXIMO_PROGRAMAS_EXIBIDOS + 20 }, (_, i) => ({ ...inventario.softwares[0], nome: `App ${i}` }));
    const { html } = await abrir(dispositivo, { ...inventario, softwares: muitos });

    expect(html.querySelectorAll('[data-testid=programa]')).toHaveLength(MAXIMO_PROGRAMAS_EXIBIDOS);
    expect(html.textContent).toContain(`Mostrando ${MAXIMO_PROGRAMAS_EXIBIDOS} de ${MAXIMO_PROGRAMAS_EXIBIDOS + 20}`);
  });

  it('desabilita a coleta sob demanda com o computador offline e esconde para revogado', async () => {
    const offline = await abrir({ ...dispositivo, online: false });
    expect(offline.html.querySelector<HTMLButtonElement>('[data-testid=atualizar-inventario]')!.disabled).toBe(true);
    expect(offline.html.textContent).toContain('disponível com o computador online');

    TestBed.resetTestingModule();
    const revogado = await abrir({ ...dispositivo, online: false, ativo: false });
    expect(revogado.html.querySelector('[data-testid=atualizar-inventario]')).toBeNull();
  });

  it('pede a coleta, espera o inventário novo chegar e mostra', async () => {
    const { fixture, http, html } = await abrir();
    vi.useFakeTimers();

    html.querySelector<HTMLButtonElement>('[data-testid=atualizar-inventario]')!.click();
    http.expectOne({ method: 'POST', url: `${url}/solicitacoes` }).flush(null, { status: 202, statusText: 'Accepted' });
    fixture.detectChanges();
    expect(html.querySelector('[data-testid=aguardando]')).not.toBeNull();

    // Primeira consulta: ainda o inventário antigo — continua esperando.
    await vi.advanceTimersByTimeAsync(2000);
    http.expectOne({ method: 'GET', url }).flush(inventario);

    // Segunda consulta: chegou o novo.
    await vi.advanceTimersByTimeAsync(2000);
    http.expectOne({ method: 'GET', url }).flush({ ...inventario, recebidoEm: '2026-12-09T12:05:00Z', hardware: { ...inventario.hardware, modelo: 'OptiPlex 7010' } });
    fixture.detectChanges();

    expect(html.querySelector('[data-testid=aguardando]')).toBeNull();
    expect(html.textContent).toContain('OptiPlex 7010');
    http.verify();
  });

  it('avisa se o agente não responder em 30 segundos', async () => {
    const { fixture, http, html } = await abrir();
    vi.useFakeTimers();

    html.querySelector<HTMLButtonElement>('[data-testid=atualizar-inventario]')!.click();
    http.expectOne({ method: 'POST', url: `${url}/solicitacoes` }).flush(null, { status: 202, statusText: 'Accepted' });
    for (let i = 0; i < 15; i++) {
      await vi.advanceTimersByTimeAsync(2000);
      http.match({ method: 'GET', url }).forEach((r) => r.flush(inventario));
    }
    fixture.detectChanges();

    expect(html.textContent).toContain('não enviou o inventário em 30 segundos');
  });

  it('mostra o motivo quando a API recusa o pedido (ex.: ficou offline)', async () => {
    const { fixture, http, html } = await abrir();

    html.querySelector<HTMLButtonElement>('[data-testid=atualizar-inventario]')!.click();
    http
      .expectOne({ method: 'POST', url: `${url}/solicitacoes` })
      .flush({ title: 'Conflito', status: 409, detail: 'O dispositivo está offline.' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();

    expect(html.textContent).toContain('O dispositivo está offline.');
    expect(html.querySelector<HTMLButtonElement>('[data-testid=atualizar-inventario]')!.disabled).toBe(false);
  });
});
