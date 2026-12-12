import { HttpClient, HttpEvent, HttpParams } from '@angular/common/http';
import { inject, Injectable, InjectionToken } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { ArquivoEnviado, Pasta } from '../models/arquivos';

/** Entrega o arquivo baixado ao navegador (nos testes, um falso: jsdom não tem download). */
export const SALVAR_ARQUIVO = new InjectionToken<(conteudo: Blob, nome: string) => void>('SALVAR_ARQUIVO', {
  providedIn: 'root',
  factory: () => (conteudo: Blob, nome: string) => {
    const url = URL.createObjectURL(conteudo);
    const link = document.createElement('a');
    link.href = url;
    link.download = nome;
    link.click();
    // O navegador já copiou a referência ao clicar; libera a memória logo depois.
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  },
});

/**
 * Arquivos de um computador (/api/dispositivos/{id}/arquivos). Tudo pede a permissão "Transferência de arquivos" e a
 * trava liberada na máquina; a API responde 403/400 aos demais. Download e envio emitem os eventos de progresso.
 */
@Injectable({ providedIn: 'root' })
export class ArquivosService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/dispositivos`;

  listar(dispositivoId: string, caminho: string): Observable<Pasta> {
    const params = caminho ? new HttpParams().set('caminho', caminho) : undefined;
    return this.http.get<Pasta>(`${this.url}/${dispositivoId}/arquivos`, { params });
  }

  baixar(dispositivoId: string, caminho: string, motivo: string): Observable<HttpEvent<Blob>> {
    return this.http.post(`${this.url}/${dispositivoId}/arquivos/download`, { caminho, motivo }, {
      responseType: 'blob',
      observe: 'events',
      reportProgress: true,
    });
  }

  enviar(dispositivoId: string, pasta: string, arquivo: File, motivo: string): Observable<HttpEvent<ArquivoEnviado>> {
    const params = new HttpParams().set('pasta', pasta).set('nome', arquivo.name).set('motivo', motivo);
    return this.http.post<ArquivoEnviado>(`${this.url}/${dispositivoId}/arquivos/envio`, arquivo, {
      params,
      headers: { 'Content-Type': 'application/octet-stream' },
      observe: 'events',
      reportProgress: true,
    });
  }
}
