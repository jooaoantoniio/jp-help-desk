import { DatePipe } from '@angular/common';
import { Component, computed, inject, input, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialogRef } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatTooltipModule } from '@angular/material/tooltip';
import { RouterLink } from '@angular/router';
import { StatusBadge } from '../../components/badges/status-badge';
import {
  iconeTipoAlerta,
  MAXIMO_SERVICOS_MONITORADOS,
  rotuloEstadoMonitorado,
  rotuloTipoAlerta,
  ServicoMonitorado,
  TipoAlerta,
  tomEstadoMonitorado,
} from '../../models/alertas';
import { Dispositivo } from '../../models/dispositivo';
import { AlertasService } from '../../services/alertas.service';
import { mensagemErro } from '../../services/erro-api';

/**
 * Aba "Alertas" do detalhe do dispositivo (Fase 5d — ADR-020): alertas deste computador e os serviços monitorados nele.
 * Serviços entram na lista pela aba "Processos e serviços" (botão de sino); aqui dá para ver o último estado e remover,
 * mesmo com o computador offline.
 */
@Component({
  selector: 'app-alertas-dispositivo',
  imports: [DatePipe, RouterLink, MatButtonModule, MatIconModule, MatTooltipModule, StatusBadge],
  template: `
    @if (alertas.error()) {
      <p class="aviso aviso--erro" role="alert">{{ erro(alertas.error()) }}</p>
    } @else if (dados(); as d) {
      <h3>Abertos</h3>
      @if (d.abertos.length === 0) {
        <p class="vazio" data-testid="sem-alertas">Nenhum alerta aberto neste computador.</p>
      } @else {
        <ul class="lista" data-testid="alertas-abertos">
          @for (a of d.abertos; track a.id) {
            <li>
              <span class="tipo"><mat-icon aria-hidden="true">{{ icone(a.tipo) }}</mat-icon>{{ rotulo(a.tipo) }}</span>
              <span class="quando">desde {{ a.abertoEm | date: 'dd/MM HH:mm' }}</span>
              <p class="descricao">{{ a.descricao }}</p>
              @if (a.chamadoId) {
                <a [routerLink]="['/chamados', a.chamadoId]" (click)="fechar()">Chamado #{{ a.chamadoId }}</a>
                @if (a.statusChamado) { <app-status-badge [status]="a.statusChamado" /> }
              }
            </li>
          }
        </ul>
      }

      @if (d.resolvidos.length > 0) {
        <h3>Resolvidos recentemente</h3>
        <ul class="lista lista--resolvidos" data-testid="alertas-resolvidos">
          @for (a of d.resolvidos.slice(0, 10); track a.id) {
            <li>
              <span class="tipo"><mat-icon aria-hidden="true">{{ icone(a.tipo) }}</mat-icon>{{ rotulo(a.tipo) }}</span>
              <span class="quando">{{ a.abertoEm | date: 'dd/MM HH:mm' }} → {{ a.resolvidoEm | date: 'dd/MM HH:mm' }}</span>
              <p class="descricao">{{ a.resolucao }}</p>
            </li>
          }
        </ul>
      }
    }

    <h3>Serviços monitorados</h3>
    <p class="dica">
      Um serviço monitorado fora de execução abre um alerta e um chamado. Para incluir, use o sino na aba
      "Processos e serviços" (até {{ maximo }} por computador).
    </p>
    @if (monitorados.error()) {
      <p class="aviso aviso--erro" role="alert">{{ erro(monitorados.error()) }}</p>
    } @else if (monitorados.hasValue()) {
      @if (monitorados.value().length === 0) {
        <p class="vazio" data-testid="sem-monitorados">Nenhum serviço monitorado neste computador.</p>
      } @else {
        <table class="tabela" data-testid="tabela-monitorados">
          <thead><tr><th>Serviço</th><th>Último estado</th><th>Lido às</th><th></th></tr></thead>
          <tbody>
            @for (s of monitorados.value(); track s.id) {
              <tr>
                <td>{{ s.nomeExibicao }} <span class="secundario">{{ s.nome }}</span></td>
                <td><span class="estado" [class]="'estado--' + tom(s)">{{ estado(s) }}</span></td>
                <td>{{ (s.verificadoEm | date: 'dd/MM HH:mm') ?? '–' }}</td>
                <td class="acoes">
                  <button mat-icon-button type="button" (click)="remover(s)" [disabled]="removendo()"
                          matTooltip="Deixar de monitorar" [attr.aria-label]="'Deixar de monitorar ' + s.nomeExibicao"
                          [attr.data-testid]="'remover-' + s.nome">
                    <mat-icon>notifications_off</mat-icon>
                  </button>
                </td>
              </tr>
            }
          </tbody>
        </table>
      }
      @if (erroRemover(); as falha) { <p class="aviso aviso--erro" role="alert">{{ falha }}</p> }
    }
  `,
  styles: `
    :host { display: block; padding-top: 4px; }
    h3 { font-size: 15px; margin: 16px 0 8px; }
    .vazio, .dica { color: var(--jp-text-muted); font-size: 14px; margin: 4px 0; }
    .dica { font-size: 13px; }
    .lista { list-style: none; margin: 0; padding: 0; display: grid; gap: 8px; }
    .lista li { border: 1px solid var(--jp-border); border-left: 4px solid var(--jp-status-aberto-fg); border-radius: 6px; padding: 8px 12px; }
    .lista--resolvidos li { border-left-color: var(--jp-status-resolvido-fg); }
    .tipo { display: inline-flex; align-items: center; gap: 6px; font-weight: 600; }
    .tipo mat-icon { font-size: 18px; width: 18px; height: 18px; }
    .quando { color: var(--jp-text-muted); font-size: 13px; margin-left: 8px; }
    .descricao { margin: 4px 0; font-size: 14px; }
    li a { margin-right: 6px; font-size: 14px; }
    .tabela { width: 100%; border-collapse: collapse; font-size: 14px; }
    .tabela th { text-align: left; font-weight: 600; }
    .tabela th, .tabela td { padding: 6px 8px; border-bottom: 1px solid var(--jp-border); vertical-align: middle; }
    .secundario { color: var(--jp-text-muted); font-size: 12px; margin-left: 4px; }
    .acoes { width: 1%; text-align: right; }
    .estado { padding: 2px 8px; border-radius: 10px; font-size: 12px; white-space: nowrap; }
    .estado--ok { background: var(--jp-status-resolvido-bg); color: var(--jp-status-resolvido-fg); }
    .estado--problema { background: var(--jp-status-aberto-bg); color: var(--jp-status-aberto-fg); }
    .estado--neutro { background: var(--jp-status-fechado-bg); color: var(--jp-status-fechado-fg); }
  `,
})
export class AlertasDispositivo {
  readonly dispositivo = input.required<Dispositivo>();

  private readonly service = inject(AlertasService);
  /** Ao seguir o link do chamado, o diálogo fecha (a página muda por baixo dele). */
  private readonly dialogo = inject(MatDialogRef, { optional: true });

  protected readonly maximo = MAXIMO_SERVICOS_MONITORADOS;

  protected readonly alertas = rxResource({
    params: () => this.dispositivo().id,
    stream: ({ params }) => this.service.listar(params),
  });

  protected readonly monitorados = rxResource({
    params: () => this.dispositivo().id,
    stream: ({ params }) => this.service.servicosMonitorados(params),
  });

  /** value() lança no estado de erro: só lê com valor. */
  protected readonly dados = computed(() => (this.alertas.hasValue() ? this.alertas.value() : undefined));

  protected readonly removendo = signal(false);
  protected readonly erroRemover = signal<string | null>(null);

  protected remover(servico: ServicoMonitorado): void {
    this.removendo.set(true);
    this.erroRemover.set(null);
    this.service.deixarDeMonitorar(this.dispositivo().id, servico.id).subscribe({
      next: () => {
        this.removendo.set(false);
        this.monitorados.reload();
      },
      error: (erro: unknown) => {
        this.removendo.set(false);
        this.erroRemover.set(mensagemErro(erro));
      },
    });
  }

  protected fechar(): void {
    this.dialogo?.close();
  }

  protected rotulo(tipo: TipoAlerta): string {
    return rotuloTipoAlerta(tipo);
  }

  protected icone(tipo: TipoAlerta): string {
    return iconeTipoAlerta(tipo);
  }

  protected estado(servico: ServicoMonitorado): string {
    return rotuloEstadoMonitorado(servico.ultimoEstado);
  }

  protected tom(servico: ServicoMonitorado): string {
    return tomEstadoMonitorado(servico.ultimoEstado);
  }

  protected erro(erro: unknown): string {
    return mensagemErro(erro);
  }
}
