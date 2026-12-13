import { DatePipe } from '@angular/common';
import { Component, computed, DestroyRef, inject, linkedSignal, signal } from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSlideToggleModule } from '@angular/material/slide-toggle';
import { RouterLink } from '@angular/router';
import { interval } from 'rxjs';
import { StatusBadge } from '../../components/badges/status-badge';
import {
  AtualizarRegraAlerta,
  descreverRegra,
  iconeTipoAlerta,
  LIMITE_PERCENTUAL_MAXIMO,
  LIMITE_PERCENTUAL_MINIMO,
  RegraAlerta,
  regraAlterada,
  rotuloTipoAlerta,
  temLimite,
  TipoAlerta,
  TIPOS_ALERTA,
  validarRegra,
} from '../../models/alertas';
import { AlertasService } from '../../services/alertas.service';
import { AuthService } from '../../services/auth.service';
import { mensagemErro } from '../../services/erro-api';

/** A avaliação roda a cada minuto no servidor: a tela relê no mesmo ritmo. */
const INTERVALO_ATUALIZACAO_MS = 60_000;

/**
 * Painel de alertas (Remote Management, Fase 5d — ADR-020): os abertos, os resolvidos recentes e as regras globais.
 * Cada alerta abre um chamado ligado ao computador. A equipe vê; só o ADMIN altera as regras.
 */
@Component({
  selector: 'app-alertas',
  imports: [DatePipe, RouterLink, MatButtonModule, MatIconModule, MatProgressBarModule, MatSlideToggleModule, StatusBadge],
  template: `
    <div class="page-header">
      <div>
        <h1>Alertas</h1>
        <p>Computadores offline, recursos acima do limite e serviços parados. Cada alerta abre um chamado.</p>
      </div>
      <button mat-stroked-button type="button" (click)="atualizar()" [disabled]="alertas.isLoading()">
        <mat-icon>refresh</mat-icon>
        Atualizar
      </button>
    </div>

    <section class="card bloco" aria-labelledby="titulo-abertos" aria-live="polite">
      @if (alertas.isLoading()) {
        <mat-progress-bar mode="indeterminate" class="progresso" />
      }
      <h2 id="titulo-abertos">Abertos @if (dados(); as d) { <span class="contagem" data-testid="contagem-abertos">{{ d.abertos.length }}</span> }</h2>
      @if (alertas.error()) {
        <p class="aviso aviso--erro" role="alert">{{ erro(alertas.error()) }}</p>
      } @else if (dados(); as d) {
        @if (d.abertos.length === 0) {
          <p class="vazio" data-testid="sem-abertos">
            <mat-icon aria-hidden="true">check_circle</mat-icon> Nenhum alerta aberto. Os computadores estão dentro das regras.
          </p>
        } @else {
          <div class="tabela-rolagem">
            <table class="tabela" data-testid="tabela-abertos">
              <thead><tr><th>Computador</th><th>Alerta</th><th>Desde</th><th>Chamado</th></tr></thead>
              <tbody>
                @for (a of d.abertos; track a.id) {
                  <tr>
                    <td class="forte">{{ a.hostname }}</td>
                    <td>
                      <span class="tipo"><mat-icon aria-hidden="true">{{ icone(a.tipo) }}</mat-icon>{{ rotulo(a.tipo) }}</span>
                      <span class="descricao">{{ a.descricao }}</span>
                    </td>
                    <td class="data">{{ a.abertoEm | date: 'dd/MM HH:mm' }}</td>
                    <td>
                      @if (a.chamadoId) {
                        <a [routerLink]="['/chamados', a.chamadoId]" [attr.data-testid]="'chamado-' + a.id">#{{ a.chamadoId }}</a>
                        @if (a.statusChamado) { <app-status-badge [status]="a.statusChamado" /> }
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      }
    </section>

    <section class="card bloco" aria-labelledby="titulo-regras">
      <h2 id="titulo-regras">Regras</h2>
      <p class="dica">
        Valem para todos os computadores e são conferidas a cada minuto.
        @if (ehAdmin()) { Uma alteração vale a partir da próxima conferência. } @else { Só um administrador altera. }
      </p>
      @if (regras.error()) {
        <p class="aviso aviso--erro" role="alert">{{ erro(regras.error()) }}</p>
      } @else if (regras.hasValue()) {
        <ul class="regras" data-testid="regras">
          @for (r of regrasOrdenadas(); track r.tipo) {
            @let e = edicoes()[r.tipo];
            <li class="regra" [attr.data-testid]="'regra-' + r.tipo">
              <div class="regra__cabecalho">
                <span class="tipo"><mat-icon aria-hidden="true">{{ icone(r.tipo) }}</mat-icon>{{ rotulo(r.tipo) }}</span>
                @if (ehAdmin()) {
                  <mat-slide-toggle [checked]="e.ativa" (change)="editar(r.tipo, { ativa: $event.checked })"
                                    [attr.data-testid]="'ativa-' + r.tipo">{{ e.ativa ? 'Ligada' : 'Desligada' }}</mat-slide-toggle>
                } @else {
                  <span class="situacao" [class.situacao--desligada]="!r.ativa">{{ r.ativa ? 'Ligada' : 'Desligada' }}</span>
                }
              </div>
              <p class="regra__frase">{{ descrever(ehAdmin() ? e : r, r.tipo) }}</p>
              @if (ehAdmin()) {
                <div class="regra__campos">
                  @if (comLimite(r.tipo)) {
                    <label>Limite (%)
                      <input class="entrada" type="number" [min]="limiteMinimo" [max]="limiteMaximo" step="1"
                             [value]="e.limitePercentual" (input)="editarNumero(r.tipo, 'limitePercentual', $event)"
                             [attr.data-testid]="'limite-' + r.tipo" />
                    </label>
                  }
                  <label>Duração (min)
                    <input class="entrada" type="number" [min]="r.duracaoMinimaMinutos" [max]="r.duracaoMaximaMinutos" step="1"
                           [value]="e.duracaoMinutos" (input)="editarNumero(r.tipo, 'duracaoMinutos', $event)"
                           [attr.data-testid]="'duracao-' + r.tipo" />
                  </label>
                  <button mat-flat-button type="button" [disabled]="!podeSalvar(r)" (click)="salvar(r)" [attr.data-testid]="'salvar-' + r.tipo">
                    Salvar
                  </button>
                </div>
                @if (problema(r); as p) { <p class="aviso aviso--erro" role="alert">{{ p }}</p> }
                @if (erros()[r.tipo]; as falha) { <p class="aviso aviso--erro" role="alert">{{ falha }}</p> }
              }
              @if (r.atualizadaEm) {
                <p class="dica">Alterada por {{ r.atualizadaPor }} em {{ r.atualizadaEm | date: 'dd/MM/yyyy HH:mm' }}.</p>
              }
            </li>
          }
        </ul>
      }
    </section>

    <section class="card bloco" aria-labelledby="titulo-resolvidos">
      <h2 id="titulo-resolvidos">Resolvidos recentemente</h2>
      @if (dados(); as d) {
        @if (d.resolvidos.length === 0) {
          <p class="vazio">Nenhum alerta resolvido ainda.</p>
        } @else {
          <div class="tabela-rolagem">
            <table class="tabela" data-testid="tabela-resolvidos">
              <thead><tr><th>Computador</th><th>Alerta</th><th>Aberto</th><th>Resolvido</th><th>Chamado</th></tr></thead>
              <tbody>
                @for (a of d.resolvidos; track a.id) {
                  <tr>
                    <td class="forte">{{ a.hostname }}</td>
                    <td>
                      <span class="tipo"><mat-icon aria-hidden="true">{{ icone(a.tipo) }}</mat-icon>{{ rotulo(a.tipo) }}</span>
                      <span class="descricao">{{ a.resolucao }}</span>
                    </td>
                    <td class="data">{{ a.abertoEm | date: 'dd/MM HH:mm' }}</td>
                    <td class="data">{{ a.resolvidoEm | date: 'dd/MM HH:mm' }}</td>
                    <td>
                      @if (a.chamadoId) {
                        <a [routerLink]="['/chamados', a.chamadoId]">#{{ a.chamadoId }}</a>
                        @if (a.statusChamado) { <app-status-badge [status]="a.statusChamado" /> }
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      }
    </section>
  `,
  styles: `
    .bloco { position: relative; padding: 16px 20px; margin-bottom: 16px; }
    .bloco h2 { font-size: 18px; margin: 0 0 12px; display: flex; align-items: center; gap: 8px; }
    .progresso { position: absolute; top: 0; left: 0; right: 0; }
    .contagem { font-size: 13px; padding: 1px 8px; border-radius: 10px; background: var(--jp-status-aberto-bg); color: var(--jp-status-aberto-fg); }
    .vazio { display: flex; align-items: center; gap: 6px; color: var(--jp-text-muted); margin: 4px 0; }
    .dica { color: var(--jp-text-muted); font-size: 13px; margin: 4px 0 8px; }
    .tabela-rolagem { overflow: auto; }
    .tabela { width: 100%; border-collapse: collapse; font-size: 14px; }
    .tabela th { text-align: left; font-weight: 600; }
    .tabela th, .tabela td { padding: 8px; border-bottom: 1px solid var(--jp-border); vertical-align: top; }
    .forte { font-weight: 600; white-space: nowrap; }
    .data { white-space: nowrap; }
    .tipo { display: inline-flex; align-items: center; gap: 6px; font-weight: 500; }
    .tipo mat-icon { font-size: 18px; width: 18px; height: 18px; }
    .descricao { display: block; color: var(--jp-text-muted); font-size: 13px; margin-top: 2px; }
    td a { margin-right: 6px; }
    .regras { list-style: none; margin: 0; padding: 0; display: grid; gap: 12px; grid-template-columns: repeat(auto-fill, minmax(280px, 1fr)); }
    .regra { border: 1px solid var(--jp-border); border-radius: 8px; padding: 12px; }
    .regra__cabecalho { display: flex; justify-content: space-between; align-items: center; gap: 8px; }
    .regra__frase { margin: 8px 0; font-size: 14px; }
    .regra__campos { display: flex; flex-wrap: wrap; align-items: flex-end; gap: 8px 12px; }
    .regra__campos label { display: flex; flex-direction: column; gap: 4px; font-size: 13px; color: var(--jp-text-muted); }
    .entrada { width: 90px; padding: 6px 8px; border: 1px solid var(--jp-border); border-radius: 6px; font: inherit; background: transparent; color: var(--jp-text); }
    .situacao { font-size: 13px; color: var(--jp-status-resolvido-fg); }
    .situacao--desligada { color: var(--jp-text-muted); }
    .aviso--erro { margin: 8px 0 0; }
  `,
})
export class Alertas {
  private readonly service = inject(AlertasService);
  private readonly auth = inject(AuthService);

  protected readonly ehAdmin = computed(() => this.auth.temPerfil('ADMIN'));
  protected readonly limiteMinimo = LIMITE_PERCENTUAL_MINIMO;
  protected readonly limiteMaximo = LIMITE_PERCENTUAL_MAXIMO;

  protected readonly alertas = rxResource({ stream: () => this.service.listar() });
  protected readonly regras = rxResource({ stream: () => this.service.regras() });

  /** value() lança no estado de erro: só lê com valor. */
  protected readonly dados = computed(() => (this.alertas.hasValue() ? this.alertas.value() : undefined));

  protected readonly regrasOrdenadas = computed(() =>
    this.regras.hasValue() ? [...this.regras.value()].sort((a, b) => TIPOS_ALERTA.indexOf(a.tipo) - TIPOS_ALERTA.indexOf(b.tipo)) : [],
  );

  /** O que o ADMIN está editando; volta aos valores salvos sempre que as regras são relidas. */
  protected readonly edicoes = linkedSignal<RegraAlerta[], Record<TipoAlerta, AtualizarRegraAlerta>>({
    source: () => this.regrasOrdenadas(),
    computation: (regras) =>
      Object.fromEntries(
        regras.map((r) => [r.tipo, { ativa: r.ativa, limitePercentual: r.limitePercentual, duracaoMinutos: r.duracaoMinutos }]),
      ) as Record<TipoAlerta, AtualizarRegraAlerta>,
  });

  protected readonly salvando = signal<TipoAlerta | null>(null);
  protected readonly erros = signal<Partial<Record<TipoAlerta, string>>>({});

  constructor() {
    interval(INTERVALO_ATUALIZACAO_MS)
      .pipe(takeUntilDestroyed(inject(DestroyRef)))
      .subscribe(() => this.alertas.reload());
  }

  protected atualizar(): void {
    this.alertas.reload();
    this.regras.reload();
  }

  protected editar(tipo: TipoAlerta, mudanca: Partial<AtualizarRegraAlerta>): void {
    this.edicoes.update((atual) => ({ ...atual, [tipo]: { ...atual[tipo], ...mudanca } }));
    this.erros.update((atual) => ({ ...atual, [tipo]: undefined }));
  }

  protected editarNumero(tipo: TipoAlerta, campo: 'limitePercentual' | 'duracaoMinutos', evento: Event): void {
    const texto = (evento.target as HTMLInputElement).value;
    this.editar(tipo, { [campo]: texto === '' ? NaN : Number(texto) });
  }

  protected problema(regra: RegraAlerta): string | null {
    const edicao = this.edicoes()[regra.tipo];
    return edicao && regraAlterada(regra, edicao) ? validarRegra(regra, edicao) : null;
  }

  protected podeSalvar(regra: RegraAlerta): boolean {
    const edicao = this.edicoes()[regra.tipo];
    return !!edicao && this.salvando() === null && regraAlterada(regra, edicao) && validarRegra(regra, edicao) === null;
  }

  protected salvar(regra: RegraAlerta): void {
    if (!this.podeSalvar(regra)) {
      return;
    }
    const edicao = this.edicoes()[regra.tipo];
    this.salvando.set(regra.tipo);
    this.service
      .atualizarRegra(regra.tipo, { ...edicao, limitePercentual: temLimite(regra.tipo) ? edicao.limitePercentual : null })
      .subscribe({
        next: (salva) => {
          this.salvando.set(null);
          this.regras.update((regras) => regras?.map((r) => (r.tipo === salva.tipo ? salva : r)));
        },
        error: (erro: unknown) => {
          this.salvando.set(null);
          this.erros.update((atual) => ({ ...atual, [regra.tipo]: mensagemErro(erro) }));
        },
      });
  }

  protected descrever(regra: Pick<RegraAlerta, 'ativa' | 'limitePercentual' | 'duracaoMinutos'>, tipo: TipoAlerta): string {
    return descreverRegra({ ...regra, tipo });
  }

  protected comLimite(tipo: TipoAlerta): boolean {
    return temLimite(tipo);
  }

  protected rotulo(tipo: TipoAlerta): string {
    return rotuloTipoAlerta(tipo);
  }

  protected icone(tipo: TipoAlerta): string {
    return iconeTipoAlerta(tipo);
  }

  protected erro(erro: unknown): string {
    return mensagemErro(erro);
  }
}
