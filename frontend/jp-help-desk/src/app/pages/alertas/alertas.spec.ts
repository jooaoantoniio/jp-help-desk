import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Alertas as DadosAlertas, RegraAlerta } from '../../models/alertas';
import { Usuario } from '../../models/usuario';
import { salvarSessao, usuarioTeste } from '../../testing/sessao';
import { Alertas } from './alertas';

describe('Alertas (página)', () => {
  const admin: Usuario = { ...usuarioTeste, id: 1, nome: 'Administrador', perfil: 'ADMIN' };
  const tecnico: Usuario = { ...usuarioTeste, id: 2, perfil: 'TECNICO' };

  const regras: RegraAlerta[] = [
    { tipo: 'SERVICO', ativa: true, limitePercentual: null, duracaoMinutos: 3, duracaoMinimaMinutos: 1, duracaoMaximaMinutos: 60, atualizadaEm: null, atualizadaPor: null },
    { tipo: 'CPU', ativa: true, limitePercentual: 90, duracaoMinutos: 10, duracaoMinimaMinutos: 1, duracaoMaximaMinutos: 60, atualizadaEm: null, atualizadaPor: null },
    { tipo: 'OFFLINE', ativa: true, limitePercentual: null, duracaoMinutos: 10, duracaoMinimaMinutos: 2, duracaoMaximaMinutos: 1440, atualizadaEm: null, atualizadaPor: null },
  ];

  const dados: DadosAlertas = {
    abertos: [
      {
        id: 5, dispositivoId: 'd1', hostname: 'PC-FINANCEIRO', tipo: 'OFFLINE', servico: null,
        descricao: 'O computador está sem contato com o servidor há 12 minutos (regra: offline por 10 minutos).',
        abertoEm: '2026-12-13T12:00:00Z', resolvidoEm: null, resolucao: null, chamadoId: 41, statusChamado: 'ABERTO',
      },
    ],
    resolvidos: [
      {
        id: 4, dispositivoId: 'd2', hostname: 'PC-RH', tipo: 'CPU', servico: null, descricao: 'CPU acima de 90%...',
        abertoEm: '2026-12-13T10:00:00Z', resolvidoEm: '2026-12-13T10:30:00Z', resolucao: 'CPU abaixo de 90% há 10 minutos.',
        chamadoId: 40, statusChamado: 'RESOLVIDO',
      },
    ],
  };

  async function abrir(usuario: Usuario, alertas: DadosAlertas = dados) {
    salvarSessao(30, usuario);
    TestBed.configureTestingModule({
      imports: [Alertas],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    const fixture = TestBed.createComponent(Alertas);
    const http = TestBed.inject(HttpTestingController);
    TestBed.tick();
    http.expectOne('/api/alertas').flush(alertas);
    http.expectOne('/api/alertas/regras').flush(regras);
    await fixture.whenStable();
    fixture.detectChanges();
    return { fixture, http, html: fixture.nativeElement as HTMLElement };
  }

  const texto = (el: Element | null) => (el?.textContent ?? '').replace(/\s+/g, ' ').trim();

  beforeEach(() => localStorage.clear());
  afterEach(() => localStorage.clear());

  it('mostra abertos com o chamado e os resolvidos, e regras em ordem fixa', async () => {
    const { html } = await abrir(tecnico);

    expect(texto(html.querySelector('[data-testid=contagem-abertos]'))).toBe('1');
    const aberto = texto(html.querySelector('[data-testid=tabela-abertos] tbody tr'));
    expect(aberto).toContain('PC-FINANCEIRO');
    expect(aberto).toContain('Computador offline');
    expect(aberto).toContain('há 12 minutos');
    expect(html.querySelector('[data-testid=chamado-5]')!.getAttribute('href')).toBe('/chamados/41');
    expect(texto(html.querySelector('[data-testid=tabela-resolvidos]'))).toContain('CPU abaixo de 90%');

    const ordem = [...html.querySelectorAll('[data-testid=regras] > li')].map((li) => li.getAttribute('data-testid'));
    expect(ordem).toEqual(['regra-OFFLINE', 'regra-CPU', 'regra-SERVICO']);
  });

  it('técnico vê as regras sem campos de edição', async () => {
    const { html } = await abrir(tecnico);

    expect(html.querySelector('[data-testid=limite-CPU]')).toBeNull();
    expect(html.querySelector('[data-testid=salvar-CPU]')).toBeNull();
    expect(texto(html.querySelector('[data-testid=regra-CPU]'))).toContain('acima de 90% por 10 minutos');
    expect(html.textContent).toContain('Só um administrador altera.');
  });

  it('sem alertas abertos mostra o estado vazio', async () => {
    const { html } = await abrir(tecnico, { abertos: [], resolvidos: [] });

    expect(html.querySelector('[data-testid=sem-abertos]')).not.toBeNull();
    expect(html.querySelector('[data-testid=tabela-abertos]')).toBeNull();
  });

  it('admin altera a regra: salvar só com mudança válida, manda o PUT e mostra o erro da API', async () => {
    const { html, http, fixture } = await abrir(admin);
    const salvar = html.querySelector<HTMLButtonElement>('[data-testid=salvar-CPU]')!;
    expect(salvar.disabled).toBe(true); // nada mudou

    const limite = html.querySelector<HTMLInputElement>('[data-testid=limite-CPU]')!;
    limite.value = '40';
    limite.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(salvar.disabled).toBe(true);
    expect(texto(html.querySelector('[data-testid=regra-CPU]'))).toContain('entre 50% e 99%');

    limite.value = '85';
    limite.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(texto(html.querySelector('[data-testid=regra-CPU] .regra__frase'))).toContain('acima de 85%');
    salvar.click();

    const pedido = http.expectOne('/api/alertas/regras/CPU');
    expect(pedido.request.method).toBe('PUT');
    expect(pedido.request.body).toEqual({ ativa: true, limitePercentual: 85, duracaoMinutos: 10 });
    pedido.flush({ ...regras[1], limitePercentual: 85, atualizadaEm: '2026-12-13T13:00:00Z', atualizadaPor: 'Administrador' });
    fixture.detectChanges();
    expect(texto(html.querySelector('[data-testid=regra-CPU]'))).toContain('Alterada por Administrador');
    expect(salvar.disabled).toBe(true); // salvo: sem mudança pendente

    // Desligar o OFFLINE e a API recusar: a mensagem aparece na regra.
    html.querySelector('[data-testid=ativa-OFFLINE] button')!.dispatchEvent(new Event('click'));
    fixture.detectChanges();
    html.querySelector<HTMLButtonElement>('[data-testid=salvar-OFFLINE]')!.click();
    const recusado = http.expectOne('/api/alertas/regras/OFFLINE');
    expect(recusado.request.body).toEqual({ ativa: false, limitePercentual: null, duracaoMinutos: 10 });
    recusado.flush({ detail: 'A duração deve ficar entre 2 e 1440 minutos.' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();
    expect(texto(html.querySelector('[data-testid=regra-OFFLINE]'))).toContain('entre 2 e 1440');
  });
});
