import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuditoriaService, nomeDoArquivo } from './auditoria.service';

describe('AuditoriaService', () => {
  function criar() {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    return { service: TestBed.inject(AuditoriaService), http: TestBed.inject(HttpTestingController) };
  }

  it('lista com os filtros e ignora os vazios', () => {
    const { service, http } = criar();

    service.listar({ dispositivoId: 'abc-123', texto: '', semUsuario: true, tamanhoPagina: 50 }).subscribe();

    const req = http.expectOne((r) => r.url === '/api/dispositivos/auditoria');
    expect(req.request.params.keys().sort()).toEqual(['dispositivoId', 'semUsuario', 'tamanhoPagina']);
    expect(req.request.params.get('semUsuario')).toBe('true');
    http.verify();
  });

  it('exporta como Blob com o fuso, sem a paginação da tela', () => {
    const { service, http } = criar();
    let nome = '';

    service.exportar({ acao: 'SERVICO_PARADO', pagina: 3, tamanhoPagina: 20 }, 'America/Sao_Paulo')
      .subscribe((r) => (nome = nomeDoArquivo(r.headers.get('Content-Disposition'))));

    const req = http.expectOne((r) => r.url === '/api/dispositivos/auditoria/exportacao');
    expect(req.request.responseType).toBe('blob');
    expect(req.request.params.keys().sort()).toEqual(['acao', 'fuso']);
    expect(req.request.params.get('fuso')).toBe('America/Sao_Paulo');
    req.flush(new Blob(['x']), { headers: { 'Content-Disposition': 'attachment; filename=auditoria-20260110-1200.csv; filename*=UTF-8\'\'auditoria-20260110-1200.csv' } });
    expect(nome).toBe('auditoria-20260110-1200.csv');
    http.verify();
  });

  it('nome do arquivo: aceita com e sem aspas e cai no padrão sem o cabeçalho', () => {
    expect(nomeDoArquivo('attachment; filename="a b.csv"')).toBe('a b.csv');
    expect(nomeDoArquivo(null)).toBe('auditoria.csv');
  });
});
