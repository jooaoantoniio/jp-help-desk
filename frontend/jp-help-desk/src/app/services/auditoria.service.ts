import { HttpClient, HttpResponse } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { AuditoriaFiltro, EventoAuditoria, OpcoesAuditoria } from '../models/auditoria';
import { ResultadoPaginado } from '../models/comum';
import { paraHttpParams } from './http-params';

/** Trilha de auditoria do Remote Management (/api/dispositivos/auditoria). Somente ADMIN (a API responde 403 aos demais). */
@Injectable({ providedIn: 'root' })
export class AuditoriaService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/dispositivos/auditoria`;

  listar(filtro: AuditoriaFiltro = {}): Observable<ResultadoPaginado<EventoAuditoria>> {
    return this.http.get<ResultadoPaginado<EventoAuditoria>>(this.url, { params: paraHttpParams(filtro) });
  }

  opcoes(): Observable<OpcoesAuditoria> {
    return this.http.get<OpcoesAuditoria>(`${this.url}/opcoes`);
  }

  /**
   * CSV com os eventos mais recentes do filtro (página e tamanho são ignorados), com os horários no fuso do
   * navegador. A resposta completa traz o nome do arquivo (Content-Disposition).
   */
  exportar(filtro: AuditoriaFiltro, fuso: string): Observable<HttpResponse<Blob>> {
    const { pagina: _pagina, tamanhoPagina: _tamanho, ...semPaginacao } = filtro;
    return this.http.get(`${this.url}/exportacao`, {
      params: paraHttpParams({ ...semPaginacao, fuso }),
      responseType: 'blob',
      observe: 'response',
    });
  }
}

/** Nome do arquivo do cabeçalho Content-Disposition (filename="..."), ou o padrão. */
export function nomeDoArquivo(contentDisposition: string | null, padrao = 'auditoria.csv'): string {
  const nome = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(contentDisposition ?? '')?.[1];
  return nome ? decodeURIComponent(nome) : padrao;
}
