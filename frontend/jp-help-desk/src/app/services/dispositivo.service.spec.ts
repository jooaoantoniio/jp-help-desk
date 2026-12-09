import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { DispositivoService } from './dispositivo.service';

describe('DispositivoService', () => {
  function criar() {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    return { service: TestBed.inject(DispositivoService), http: TestBed.inject(HttpTestingController) };
  }

  it('lista com os filtros da API e ignora os vazios', () => {
    const { service, http } = criar();

    service.listar({ busca: '', online: false, ativo: true, pagina: 2, tamanhoPagina: 20 }).subscribe();

    const req = http.expectOne((r) => r.url === '/api/dispositivos');
    expect(req.request.params.keys().sort()).toEqual(['ativo', 'online', 'pagina', 'tamanhoPagina']);
    expect(req.request.params.get('online')).toBe('false');
    http.verify();
  });

  it('auditoria filtra pelo dispositivo', () => {
    const { service, http } = criar();

    service.auditoria('abc-123', { tamanhoPagina: 50 }).subscribe();

    const req = http.expectOne((r) => r.url === '/api/dispositivos/auditoria');
    expect(req.request.params.get('dispositivoId')).toBe('abc-123');
    expect(req.request.params.get('tamanhoPagina')).toBe('50');
  });

  it('usa os verbos e rotas do backend para revogar e para tokens', () => {
    const { service, http } = criar();

    service.revogar('abc-123').subscribe();
    service.criarToken({ descricao: 'Filial', validadeHoras: 24, usosMaximos: 3 }).subscribe();
    service.revogarToken(7).subscribe();
    service.logs('abc-123', { tamanhoPagina: 50 }).subscribe();

    http.expectOne({ method: 'DELETE', url: '/api/dispositivos/abc-123' });
    const post = http.expectOne({ method: 'POST', url: '/api/dispositivos/tokens-registro' });
    expect(post.request.body).toEqual({ descricao: 'Filial', validadeHoras: 24, usosMaximos: 3 });
    http.expectOne({ method: 'DELETE', url: '/api/dispositivos/tokens-registro/7' });
    http.expectOne((r) => r.method === 'GET' && r.url === '/api/dispositivos/abc-123/logs');
    http.verify();
  });
});
