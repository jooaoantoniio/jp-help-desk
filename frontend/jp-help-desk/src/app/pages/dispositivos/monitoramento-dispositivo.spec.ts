import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting, TestRequest } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Dispositivo } from '../../models/dispositivo';
import { Metricas, PontoMetrica } from '../../models/metricas';
import { MonitoramentoDispositivo } from './monitoramento-dispositivo';

describe('MonitoramentoDispositivo', () => {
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
    ultimoContatoEm: '2026-12-13T12:00:00Z',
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

  const agora = Date.now();
  const inicio = agora - 60 * 60_000;

  function ponto(minuto: number, cpu: number, memoria = 40, disco: number | null = 80): PontoMetrica {
    return {
      em: new Date(inicio + minuto * 60_000).toISOString(),
      amostras: 1,
      cpuMedia: cpu,
      cpuMaxima: cpu + 5,
      memoriaMedia: memoria,
      memoriaMaxima: memoria + 5,
      discoMaximo: disco,
    };
  }

  function metricas(parcial: Partial<Metricas> = {}): Metricas {
    return {
      periodo: '1h',
      inicio: new Date(inicio).toISOString(),
      fim: new Date(agora).toISOString(),
      minutosPorPonto: 1,
      ultima: {
        coletadaEm: new Date(agora - 30_000).toISOString(),
        cpuPercentual: 35.6,
        memoriaPercentual: 61.2,
        discoPercentual: 90,
        discoUnidade: 'D:',
      },
      pontos: [ponto(55, 10), ponto(56, 20), ponto(57, 30), ponto(58, 35.6, 61.2, 90)],
      ...parcial,
    };
  }

  function pedido(http: HttpTestingController, periodo: string): TestRequest {
    return http.expectOne((r) => r.url === '/api/dispositivos/d1/metricas' && r.params.get('periodo') === periodo);
  }

  async function abrir(resposta: Metricas = metricas(), d: Dispositivo = dispositivo) {
    TestBed.configureTestingModule({
      imports: [MonitoramentoDispositivo],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const fixture = TestBed.createComponent(MonitoramentoDispositivo);
    fixture.componentRef.setInput('dispositivo', d);
    const http = TestBed.inject(HttpTestingController);
    TestBed.tick();
    pedido(http, '1h').flush(resposta);
    await fixture.whenStable();
    fixture.detectChanges();
    return { fixture, http, html: fixture.nativeElement as HTMLElement };
  }

  /** Texto visível com um espaço entre elementos vizinhos (textContent cola "CPU" e "35,6%"). */
  function texto(html: HTMLElement, testid: string): string {
    const raiz = html.querySelector(`[data-testid="${testid}"]`);
    if (!raiz) {
      return '';
    }
    const partes: string[] = [];
    const caminhante = document.createTreeWalker(raiz, NodeFilter.SHOW_TEXT);
    while (caminhante.nextNode()) {
      partes.push(caminhante.currentNode.textContent ?? '');
    }
    return partes.join(' ').replace(/\s+/g, ' ').trim();
  }

  it('mostra a última medição e as três linhas com legenda e o valor no fim', async () => {
    const { html } = await abrir();

    expect(texto(html, 'cpu-atual')).toBe('CPU 35,6%');
    expect(texto(html, 'memoria-atual')).toBe('Memória 61,2%');
    expect(texto(html, 'disco-atual')).toBe('Disco D: 90%');
    expect(texto(html, 'medido')).toBe('Última medição agora.');
    expect(html.querySelectorAll('.legenda li')).toHaveLength(3);
    expect(html.querySelectorAll('path.linha')).toHaveLength(3);
    expect(texto(html, 'rotulo-cpu')).toBe('35,6%');
    expect(texto(html, 'rotulo-disco')).toBe('90%');
  });

  it('esconde os rótulos finais que se encostariam', async () => {
    const { html } = await abrir(metricas({ pontos: [ponto(57, 50, 51, 52), ponto(58, 50, 51, 52)] }));

    expect(html.querySelectorAll('.rotulo-final')).toHaveLength(0);
  });

  it('interrompe a linha onde não houve medição', async () => {
    const { html } = await abrir(metricas({ pontos: [ponto(10, 10), ponto(11, 20), ponto(40, 30), ponto(41, 40), ponto(50, 45)] }));

    expect(html.querySelectorAll('path.linha[data-serie="cpu"]')).toHaveLength(2);
    expect(html.querySelectorAll('circle.isolado')).toHaveLength(3); // o ponto sozinho, um por série
  });

  it('as setas leem cada ponto na dica, com o pico nos períodos resumidos', async () => {
    const { fixture, http, html } = await abrir();
    (html.querySelector('[data-testid="periodo-24h"] button') as HTMLButtonElement).click();
    TestBed.tick();
    pedido(http, '24h').flush(metricas({ periodo: '24h', minutosPorPonto: 15, pontos: [ponto(0, 20), ponto(15, 30)] }));
    await fixture.whenStable();
    fixture.detectChanges();

    const alvo = html.querySelector('[data-testid="alvo-grafico"]')!;
    alvo.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight' }));
    fixture.detectChanges();

    expect(texto(html, 'dica')).toContain('30% (pico 35%) CPU');
    expect(texto(html, 'dica')).toContain('80% Disco');
    alvo.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowLeft' }));
    fixture.detectChanges();
    expect(texto(html, 'dica')).toContain('20% (pico 25%) CPU');
    expect(html.querySelector('.nota')?.textContent).toContain('15 minutos');
  });

  it('a tabela mostra os pontos do mais recente para o mais antigo', async () => {
    const { fixture, html } = await abrir();

    (html.querySelector('[data-testid="alternar-tabela"]') as HTMLButtonElement).click();
    fixture.detectChanges();

    const linhas = html.querySelectorAll('[data-testid="tabela-metricas"] tbody tr');
    expect(linhas).toHaveLength(4);
    expect(linhas[0].textContent).toContain('35,6%');
    expect(linhas[3].textContent).toContain('15%'); // pico do primeiro ponto
    expect(html.querySelector('[data-testid="grafico"]')).toBeNull();
  });

  it('explica quando ainda não há medições', async () => {
    const { html } = await abrir(metricas({ ultima: null, pontos: [] }));

    expect(texto(html, 'sem-medicoes')).toContain('ainda não enviou medições');
    expect(texto(html, 'sem-pontos')).toBe('Nenhuma medição neste período.');
  });

  it('avisa quando a última medição é antiga', async () => {
    const antiga = metricas({ ultima: { ...metricas().ultima!, coletadaEm: new Date(agora - 2 * 3_600_000).toISOString() } });

    const offline = await abrir(antiga, { ...dispositivo, online: false });
    expect(texto(offline.html, 'medido')).toContain('há 2 h. Computador offline');
  });

  it('mostra o erro da API', async () => {
    TestBed.configureTestingModule({
      imports: [MonitoramentoDispositivo],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const fixture = TestBed.createComponent(MonitoramentoDispositivo);
    fixture.componentRef.setInput('dispositivo', dispositivo);
    const http = TestBed.inject(HttpTestingController);
    TestBed.tick();
    pedido(http, '1h').flush({ detail: 'Dispositivo d1 não encontrado.' }, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).querySelector('[role="alert"]')?.textContent).toContain('não encontrado');
  });
});
