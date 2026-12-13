import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { Alertas, AtualizarRegraAlerta, RegraAlerta, ServicoMonitorado, TipoAlerta } from '../models/alertas';

/** Alertas, regras (só o ADMIN altera) e serviços monitorados (Fase 5d). */
@Injectable({ providedIn: 'root' })
export class AlertasService {
  private readonly http = inject(HttpClient);
  private readonly api = environment.apiUrl;

  listar(dispositivoId?: string): Observable<Alertas> {
    const params = dispositivoId ? new HttpParams().set('dispositivoId', dispositivoId) : undefined;
    return this.http.get<Alertas>(`${this.api}/alertas`, { params });
  }

  regras(): Observable<RegraAlerta[]> {
    return this.http.get<RegraAlerta[]>(`${this.api}/alertas/regras`);
  }

  atualizarRegra(tipo: TipoAlerta, regra: AtualizarRegraAlerta): Observable<RegraAlerta> {
    return this.http.put<RegraAlerta>(`${this.api}/alertas/regras/${tipo}`, regra);
  }

  servicosMonitorados(dispositivoId: string): Observable<ServicoMonitorado[]> {
    return this.http.get<ServicoMonitorado[]>(`${this.api}/dispositivos/${dispositivoId}/servicos-monitorados`);
  }

  monitorar(dispositivoId: string, nome: string, nomeExibicao: string): Observable<ServicoMonitorado> {
    return this.http.post<ServicoMonitorado>(`${this.api}/dispositivos/${dispositivoId}/servicos-monitorados`, { nome, nomeExibicao });
  }

  deixarDeMonitorar(dispositivoId: string, servicoId: number): Observable<void> {
    return this.http.delete<void>(`${this.api}/dispositivos/${dispositivoId}/servicos-monitorados/${servicoId}`);
  }
}
