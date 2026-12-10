import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { Paginacao, ResultadoPaginado } from '../models/comum';
import {
  Dispositivo,
  DispositivoFiltro,
  EventoAuditoria,
  LogAgente,
  ResumoDispositivos,
  TokenRegistro,
  TokenRegistroCriado,
  TokenRegistroRequest,
} from '../models/dispositivo';
import { Inventario } from '../models/inventario';
import { paraHttpParams } from './http-params';

/**
 * Remote Management (/api/dispositivos). Leitura: ADMIN e TECNICO.
 * Revogação, tokens de instalação e auditoria: somente ADMIN (a API responde 403 aos demais).
 */
@Injectable({ providedIn: 'root' })
export class DispositivoService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/dispositivos`;

  listar(filtro: DispositivoFiltro = {}): Observable<ResultadoPaginado<Dispositivo>> {
    return this.http.get<ResultadoPaginado<Dispositivo>>(this.url, { params: paraHttpParams(filtro) });
  }

  resumo(): Observable<ResumoDispositivos> {
    return this.http.get<ResumoDispositivos>(`${this.url}/resumo`);
  }

  obter(id: string): Observable<Dispositivo> {
    return this.http.get<Dispositivo>(`${this.url}/${id}`);
  }

  logs(id: string, paginacao: Paginacao = {}): Observable<ResultadoPaginado<LogAgente>> {
    return this.http.get<ResultadoPaginado<LogAgente>>(`${this.url}/${id}/logs`, { params: paraHttpParams(paginacao) });
  }

  /** Inventário mais recente; null quando o agente ainda não enviou nenhum (a API responde 204). */
  inventario(id: string): Observable<Inventario | null> {
    return this.http.get<Inventario | null>(`${this.url}/${id}/inventario`);
  }

  /** Pede ao agente online uma coleta agora (202). Offline: 409. */
  solicitarInventario(id: string): Observable<void> {
    return this.http.post<void>(`${this.url}/${id}/inventario/solicitacoes`, null);
  }

  revogar(id: string): Observable<void> {
    return this.http.delete<void>(`${this.url}/${id}`);
  }

  auditoria(dispositivoId: string, paginacao: Paginacao = {}): Observable<ResultadoPaginado<EventoAuditoria>> {
    return this.http.get<ResultadoPaginado<EventoAuditoria>>(`${this.url}/auditoria`, {
      params: paraHttpParams({ dispositivoId, ...paginacao }),
    });
  }

  listarTokens(): Observable<TokenRegistro[]> {
    return this.http.get<TokenRegistro[]>(`${this.url}/tokens-registro`);
  }

  criarToken(dados: TokenRegistroRequest): Observable<TokenRegistroCriado> {
    return this.http.post<TokenRegistroCriado>(`${this.url}/tokens-registro`, dados);
  }

  revogarToken(id: number): Observable<void> {
    return this.http.delete<void>(`${this.url}/tokens-registro/${id}`);
  }
}
