import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting, TestRequest } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { EventoAuditoria, OpcoesAuditoria } from '../../models/auditoria';
import { ResultadoPaginado } from '../../models/comum';
import { SALVAR_ARQUIVO } from '../../services/arquivos.service';
import { salvarSessao, usuarioTeste } from '../../testing/sessao';
import { Auditoria, formatarInteiro } from './auditoria';

describe('Auditoria (página)', () => {
  const opcoes: OpcoesAuditoria = {
    acoes: [
      { codigo: 'SERVICO_PARADO', rotulo: 'Serviço parado', grupo: 'Processos e serviços' },
      { codigo: 'PROCESSO_ENCERRADO', rotulo: 'Processo encerrado', grupo: 'Processos e serviços' },
      { codigo: 'ALERTA_ABERTO', rotulo: 'Alerta aberto', grupo: 'Alertas' },
    ],
    grupos: ['Processos e serviços', 'Alertas'],
    usuarios: [{ id: 1, nome: 'Administrador' }],
    dispositivos: [
      { id: 'd1', hostname: 'PC-FINANCEIRO', ativo: true },
      { id: 'd2', hostname: 'PC-ANTIGO', ativo: false },
      { id: 'd3000000-0000', hostname: null, ativo: false },
    ],
  };

  const eventos: EventoAuditoria[] = [
    {
      id: 2, acao: 'ALERTA_ABERTO', acaoDescricao: 'Alerta aberto', usuario: null, dispositivoId: 'd3000000-0000', hostname: null,
      detalhes: 'Alerta OFFLINE aberto', ip: null, ocorridoEm: '2026-01-10T15:01:00Z',
    },
    {
      id: 1, acao: 'SERVICO_PARADO', acaoDescricao: 'Serviço parado', usuario: { id: 1, nome: 'Administrador' },
      dispositivoId: 'd1', hostname: 'PC-FINANCEIRO', detalhes: 'Administrador parou o serviço "Spooler"', ip: '10.0.0.1',
      ocorridoEm: '2026-01-10T15:00:00Z',
    },
  ];

  const pagina = (itens: EventoAuditoria[], totalItens = itens.length): ResultadoPaginado<EventoAuditoria> =>
    ({ itens, pagina: 1, tamanhoPagina: 20, totalItens, totalPaginas: Math.ceil(totalItens / 20) });

  let salvos: { conteudo: Blob; nome: string }[];

  async function abrir(url = '/auditoria', responderOpcoes = true) {
    salvarSessao(30, { ...usuarioTeste, id: 1, nome: 'Administrador', perfil: 'ADMIN' });
    salvos = [];
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(), provideHttpClientTesting(),
        provideRouter([{ path: 'auditoria', component: Auditoria }]),
        { provide: SALVAR_ARQUIVO, useValue: (conteudo: Blob, nome: string) => salvos.push({ conteudo, nome }) },
      ],
    });
    const harness = await RouterTestingHarness.create();
    const http = TestBed.inject(HttpTestingController);
    await harness.navigateByUrl(url, Auditoria);
    TestBed.tick();
    const lista = http.expectOne((r) => r.url === '/api/dispositivos/auditoria');
    const reqOpcoes = http.expectOne('/api/dispositivos/auditoria/opcoes');
    if (responderOpcoes) {
      reqOpcoes.flush(opcoes);
    }
    return { harness, http, lista, reqOpcoes, html: harness.routeNativeElement as HTMLElement };
  }

  async function responder(harness: RouterTestingHarness, req: TestRequest, dados = pagina(eventos)) {
    req.flush(dados);
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  const texto = (el: Element | null) => (el?.textContent ?? '').replace(/\s+/g, ' ').trim();

  beforeEach(() => localStorage.clear());
  afterEach(() => localStorage.clear());

  it('mostra cada evento com rótulo, pessoa ou sistema e computador (apagado pelo Id)', async () => {
    const { harness, lista, html } = await abrir();
    await responder(harness, lista);

    const linhas = [...html.querySelectorAll('tr[mat-row]')].map(texto);
    expect(linhas[0]).toContain('Alerta aberto');
    expect(linhas[0]).toContain('Agente ou sistema');
    expect(linhas[0]).toContain('d3000000… (apagado)');
    expect(linhas[1]).toContain('Serviço parado');
    expect(linhas[1]).toContain('SERVICO_PARADO');
    expect(linhas[1]).toContain('Administrador');
    expect(linhas[1]).toContain('PC-FINANCEIRO');
    expect(linhas[1]).toContain('10.0.0.1');
    expect(texto(html.querySelector('[data-testid=total]'))).toBe('2 evento(s)');
  });

  it('abre já filtrada pela URL (link vindo do computador) e manda o filtro para a API', async () => {
    // As opções chegam DEPOIS da lista (no navegador real, com a API ocupada, acontece).
    const { harness, lista, reqOpcoes } = await abrir('/auditoria?dispositivoId=d1&usuario=sem&grupo=Alertas&de=2026-01-10', false);

    expect(lista.request.params.get('dispositivoId')).toBe('d1');
    expect(lista.request.params.get('semUsuario')).toBe('true');
    expect(lista.request.params.get('grupo')).toBe('Alertas');
    expect(lista.request.params.get('de')).toBe(new Date(2026, 0, 10).toISOString());
    expect(lista.request.params.get('tamanhoPagina')).toBe('20');
    lista.flush(pagina(eventos));
    TestBed.tick();
    reqOpcoes.flush(opcoes);
    await harness.fixture.whenStable();
    harness.detectChanges();

    // Os campos mostram o filtro que veio da URL (as opções chegam depois do formulário).
    const html = harness.routeNativeElement as HTMLElement;
    const campo = (rotulo: string) =>
      texto([...html.querySelectorAll('mat-form-field')].find((f) => texto(f.querySelector('mat-label')) === rotulo)!.querySelector('mat-select'));
    expect(campo('Computador')).toBe('PC-FINANCEIRO');
    expect(campo('Feito por')).toBe('Agente ou sistema (sem pessoa)');
    expect(campo('Tipo')).toBe('Alertas');
  });

  it('aplicar filtros vai para a URL e refaz a busca na página 1', async () => {
    const { harness, http, lista, html } = await abrir('/auditoria?pagina=3');
    await responder(harness, lista);

    const comp = harness.routeDebugElement!.componentInstance as Auditoria;
    const form = (comp as unknown as { form: Auditoria['form'] }).form;
    form.patchValue({ texto: ' Spooler ', acao: 'SERVICO_PARADO' });
    html.querySelector<HTMLButtonElement>('button[type=submit]')!.click();
    await new Promise((r) => setTimeout(r, 0));
    TestBed.tick();

    expect(TestBed.inject(Router).url).toBe('/auditoria?texto=Spooler&acao=SERVICO_PARADO');
    const nova = http.expectOne((r) => r.url === '/api/dispositivos/auditoria');
    expect(nova.request.params.get('texto')).toBe('Spooler');
    expect(nova.request.params.get('pagina')).toBe('1');
    await responder(harness, nova);
  });

  it('trocar o tipo restringe as ações e limpa a que não pertence ao grupo', async () => {
    const { harness, lista } = await abrir('/auditoria?acao=SERVICO_PARADO');
    await responder(harness, lista);
    const comp = harness.routeDebugElement!.componentInstance as unknown as {
      form: Auditoria['form'];
      acoes: () => { codigo: string }[];
    };

    comp.form.controls.grupo.setValue('Processos e serviços');
    expect(comp.acoes().map((a) => a.codigo)).toEqual(['SERVICO_PARADO', 'PROCESSO_ENCERRADO']);
    expect(comp.form.controls.acao.value).toBe('SERVICO_PARADO');

    comp.form.controls.grupo.setValue('Alertas');
    expect(comp.form.controls.acao.value).toBeNull();
  });

  it('nas opções de computador, revogado e apagado ficam identificados', async () => {
    const { harness, lista } = await abrir();
    await responder(harness, lista);
    const comp = harness.routeDebugElement!.componentInstance as unknown as {
      rotuloDispositivo: (d: OpcoesAuditoria['dispositivos'][number]) => string;
    };

    expect(opcoes.dispositivos.map((d) => comp.rotuloDispositivo(d))).toEqual(['PC-FINANCEIRO', 'PC-ANTIGO (revogado)', 'd3000000… (apagado)']);
  });

  it('exporta o filtro atual com o fuso do navegador, salva o arquivo e recarrega a lista', async () => {
    const { harness, http, lista, html } = await abrir('/auditoria?acao=SERVICO_PARADO&pagina=2');
    await responder(harness, lista);

    html.querySelector<HTMLButtonElement>('[data-testid=exportar]')!.click();
    const req = http.expectOne((r) => r.url === '/api/dispositivos/auditoria/exportacao');
    expect(req.request.params.get('acao')).toBe('SERVICO_PARADO');
    expect(req.request.params.has('pagina')).toBe(false);
    expect(req.request.params.get('fuso')).toBe(Intl.DateTimeFormat().resolvedOptions().timeZone);
    req.flush(new Blob(['csv']), {
      headers: { 'Content-Disposition': 'attachment; filename=auditoria-20260110-1200.csv', 'X-Total-Eventos': '2' },
    });
    TestBed.tick();
    await responder(harness, http.expectOne((r) => r.url === '/api/dispositivos/auditoria'));

    expect(salvos.map((s) => s.nome)).toEqual(['auditoria-20260110-1200.csv']);
    expect(texto(html.querySelector('[data-testid=mensagem-exportacao]'))).toBe(
      'Exportados 2 evento(s). A exportação ficou registrada na auditoria.');
  });

  it('acima do limite avisa que só os 10.000 mais recentes foram exportados', async () => {
    const { harness, http, lista, html } = await abrir();
    await responder(harness, lista, pagina(eventos, 12_345));
    expect(texto(html.querySelector('[data-testid=total]'))).toContain('a exportação leva os 10000 mais recentes');

    html.querySelector<HTMLButtonElement>('[data-testid=exportar]')!.click();
    http.expectOne((r) => r.url === '/api/dispositivos/auditoria/exportacao')
      .flush(new Blob(['csv']), { headers: { 'X-Total-Eventos': '12345' } });
    TestBed.tick();
    await responder(harness, http.expectOne((r) => r.url === '/api/dispositivos/auditoria'), pagina(eventos, 12_345));

    expect(texto(html.querySelector('[data-testid=mensagem-exportacao]'))).toBe(
      'Exportados os 10.000 eventos mais recentes de 12.345. Para o restante, filtre um período menor.');
    expect(salvos[0].nome).toBe('auditoria.csv');
  });

  it('erro da exportação mostra o motivo do ProblemDetails (que chega como Blob)', async () => {
    const { harness, http, lista, html } = await abrir();
    await responder(harness, lista);

    html.querySelector<HTMLButtonElement>('[data-testid=exportar]')!.click();
    http.expectOne((r) => r.url === '/api/dispositivos/auditoria/exportacao').flush(
      new Blob([JSON.stringify({ status: 400, title: 'Dados inválidos', errors: { de: ['A data inicial deve ser menor ou igual à data final.'] } })]),
      { status: 400, statusText: 'Bad Request' });
    await new Promise((r) => setTimeout(r, 0));
    await harness.fixture.whenStable();
    harness.detectChanges();

    expect(texto(html.querySelector('.aviso--erro'))).toContain('A data inicial deve ser menor ou igual à data final.');
    expect(salvos).toEqual([]);
  });

  it('sem eventos: botão de exportar desligado e mensagem de vazio', async () => {
    const { harness, lista, html } = await abrir('/auditoria?texto=nada');
    await responder(harness, lista, pagina([]));

    expect(html.querySelector<HTMLButtonElement>('[data-testid=exportar]')!.disabled).toBe(true);
    expect(texto(html.querySelector('.resultados__estado'))).toContain('Nenhum evento encontrado com esses filtros.');
  });

  it('formata inteiros com ponto de milhar', () => {
    expect(formatarInteiro(0)).toBe('0');
    expect(formatarInteiro(10000)).toBe('10.000');
    expect(formatarInteiro(1234567)).toBe('1.234.567');
  });
});
