import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Alertas, ServicoMonitorado } from '../../models/alertas';
import { Dispositivo } from '../../models/dispositivo';
import { AlertasDispositivo } from './alertas-dispositivo';

describe('AlertasDispositivo', () => {
  const dispositivo = { id: 'd1', hostname: 'PC-FINANCEIRO', online: false, ativo: true } as Dispositivo;

  const alertas: Alertas = {
    abertos: [
      {
        id: 9, dispositivoId: 'd1', hostname: 'PC-FINANCEIRO', tipo: 'SERVICO', servico: 'Spooler',
        descricao: 'O serviço "Spooler de Impressão" (Spooler) está PARADO há 5 minutos.',
        abertoEm: '2026-12-13T12:00:00Z', resolvidoEm: null, resolucao: null, chamadoId: 50, statusChamado: 'ABERTO',
      },
    ],
    resolvidos: [],
  };

  const monitorados: ServicoMonitorado[] = [
    {
      id: 3, nome: 'Spooler', nomeExibicao: 'Spooler de Impressão', criadoEm: '2026-12-13T11:00:00Z', criadoPor: 'Técnico',
      ultimoEstado: 'PARADO', verificadoEm: '2026-12-13T12:05:00Z', paradoDesde: '2026-12-13T11:55:00Z',
    },
    {
      id: 4, nome: 'W32Time', nomeExibicao: 'Horário do Windows', criadoEm: '2026-12-13T11:00:00Z', criadoPor: 'Técnico',
      ultimoEstado: null, verificadoEm: null, paradoDesde: null,
    },
  ];

  async function abrir() {
    TestBed.configureTestingModule({
      imports: [AlertasDispositivo],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    const fixture = TestBed.createComponent(AlertasDispositivo);
    fixture.componentRef.setInput('dispositivo', dispositivo);
    const http = TestBed.inject(HttpTestingController);
    TestBed.tick();
    http.expectOne('/api/alertas?dispositivoId=d1').flush(alertas);
    http.expectOne('/api/dispositivos/d1/servicos-monitorados').flush(monitorados);
    await fixture.whenStable();
    fixture.detectChanges();
    return { fixture, http, html: fixture.nativeElement as HTMLElement };
  }

  const linhas = (html: HTMLElement) =>
    [...html.querySelectorAll('[data-testid=tabela-monitorados] tbody tr')].map((tr) => tr.textContent!.replace(/\s+/g, ' ').trim());

  it('mostra os alertas do computador e os serviços monitorados mesmo offline', async () => {
    const { html } = await abrir();

    const aberto = html.querySelector('[data-testid=alertas-abertos] li')!.textContent!;
    expect(aberto).toContain('Serviço parado');
    expect(aberto).toContain('PARADO há 5 minutos');
    expect(html.querySelector('[data-testid=alertas-abertos] a')!.getAttribute('href')).toBe('/chamados/50');
    expect(html.querySelector('[data-testid=alertas-resolvidos]')).toBeNull();
    expect(linhas(html)[0]).toContain('Parado');
    expect(linhas(html)[1]).toContain('Ainda não lido');
  });

  it('remove um serviço monitorado e relê a lista', async () => {
    const { html, http, fixture } = await abrir();

    html.querySelector<HTMLButtonElement>('[data-testid=remover-W32Time]')!.click();
    const pedido = http.expectOne('/api/dispositivos/d1/servicos-monitorados/4');
    expect(pedido.request.method).toBe('DELETE');
    pedido.flush(null);
    TestBed.tick();
    http.expectOne('/api/dispositivos/d1/servicos-monitorados').flush([monitorados[0]]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(linhas(html)).toHaveLength(1);
  });
});
