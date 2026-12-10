import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { ComandoComSaida, ComandoRemoto, ExecutarComandoRequest } from '../models/comando';
import { Paginacao, ResultadoPaginado } from '../models/comum';
import { paraHttpParams } from './http-params';

/**
 * Terminal remoto (/api/dispositivos/{id}/comandos). Executar e cancelar: quem tem a permissão "Terminal remoto".
 * Histórico e saída: quem tem a permissão ou ADMIN. A API responde 403 aos demais.
 */
@Injectable({ providedIn: 'root' })
export class ComandoService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/dispositivos`;

  /** Envia o comando ao agente (202). A execução é acompanhada por obter(). */
  executar(dispositivoId: string, dados: ExecutarComandoRequest): Observable<ComandoRemoto> {
    return this.http.post<ComandoRemoto>(`${this.url}/${dispositivoId}/comandos`, dados);
  }

  listar(dispositivoId: string, paginacao: Paginacao = {}): Observable<ResultadoPaginado<ComandoRemoto>> {
    return this.http.get<ResultadoPaginado<ComandoRemoto>>(`${this.url}/${dispositivoId}/comandos`, {
      params: paraHttpParams(paginacao),
    });
  }

  /** Status atual e os trechos de saída a partir de "aPartirDe" (só o que ainda não foi recebido). */
  obter(dispositivoId: string, comandoId: string, aPartirDe = 0): Observable<ComandoComSaida> {
    return this.http.get<ComandoComSaida>(`${this.url}/${dispositivoId}/comandos/${comandoId}`, {
      params: paraHttpParams({ aPartirDe }),
    });
  }

  cancelar(dispositivoId: string, comandoId: string): Observable<ComandoRemoto> {
    return this.http.post<ComandoRemoto>(`${this.url}/${dispositivoId}/comandos/${comandoId}/cancelamento`, null);
  }
}