import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { AcaoServico, ListaProcessos, ListaServicos, ResultadoAcaoGerenciamento } from '../models/gerenciamento';

/**
 * Processos e serviços (/api/dispositivos/{id}/processos e /servicos). Listas: equipe. Ações: permissão
 * "Gerenciamento remoto" e trava liberada na máquina; a API responde 403/400 aos demais.
 */
@Injectable({ providedIn: 'root' })
export class GerenciamentoService {
  private readonly http = inject(HttpClient);
  private readonly url = `${environment.apiUrl}/dispositivos`;

  processos(dispositivoId: string): Observable<ListaProcessos> {
    return this.http.get<ListaProcessos>(`${this.url}/${dispositivoId}/processos`);
  }

  servicos(dispositivoId: string): Observable<ListaServicos> {
    return this.http.get<ListaServicos>(`${this.url}/${dispositivoId}/servicos`);
  }

  encerrarProcesso(
    dispositivoId: string,
    pid: number,
    dados: { nome: string; iniciadoEm: string | null; motivo: string },
  ): Observable<ResultadoAcaoGerenciamento> {
    return this.http.post<ResultadoAcaoGerenciamento>(`${this.url}/${dispositivoId}/processos/${pid}/encerramento`, dados);
  }

  alterarServico(dispositivoId: string, servico: string, acao: AcaoServico, motivo: string): Observable<ResultadoAcaoGerenciamento> {
    return this.http.post<ResultadoAcaoGerenciamento>(
      `${this.url}/${dispositivoId}/servicos/${encodeURIComponent(servico)}/acoes`,
      { acao, motivo },
    );
  }
}
