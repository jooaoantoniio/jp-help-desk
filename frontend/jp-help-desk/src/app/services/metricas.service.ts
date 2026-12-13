import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { Metricas, PeriodoMetricas } from '../models/metricas';

/** Monitoramento contínuo (/api/dispositivos/{id}/metricas). Leitura para a equipe. */
@Injectable({ providedIn: 'root' })
export class MetricasService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/dispositivos`;

  obter(dispositivoId: string, periodo: PeriodoMetricas): Observable<Metricas> {
    return this.http.get<Metricas>(`${this.url}/${dispositivoId}/metricas`, { params: new HttpParams().set('periodo', periodo) });
  }
}
