import { Component, computed, DestroyRef, inject, input, signal } from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { interval } from 'rxjs';
import { Dispositivo } from '../../models/dispositivo';
import {
  AreaGrafico,
  caminhoSvg,
  formatarPercentual,
  IDADE_AMOSTRA_RECENTE_MS,
  idadeMedicao,
  instantePonto,
  marcasTempo,
  PERIODOS,
  PeriodoMetricas,
  PontoMetrica,
  pontoMaisProximo,
  posicaoX,
  posicaoY,
  rotuloDataHora,
  SERIES,
  trechos,
} from '../../models/metricas';
import { mensagemErro } from '../../services/erro-api';
import { MetricasService } from '../../services/metricas.service';

/** O agente manda uma amostra por minuto: a aba relê no mesmo ritmo enquanto está aberta. */
export const INTERVALO_ATUALIZACAO_MS = 60_000;

/** Tamanho do desenho (viewBox): o SVG estica na largura da aba. */
const LARGURA = 640;
const ALTURA = 220;
const AREA: AreaGrafico = { x: 40, y: 10, largura: LARGURA - 40 - 64, altura: ALTURA - 10 - 26 };

/** Rótulos de fim de linha mais próximos que isso se sobrepõem: ficam só a legenda, a dica e a tabela. */
const DISTANCIA_MINIMA_ROTULOS = 14;

/** Aba "Monitoramento" do detalhe do dispositivo: última medição e histórico de CPU, memória e disco. */
@Component({
  selector: 'app-monitoramento-dispositivo',
  imports: [MatButtonModule, MatButtonToggleModule, MatIconModule, MatProgressBarModule],
  template: `
    @if (dados(); as m) {
      @if (m.ultima; as u) {
        <div class="cartoes">
          <div class="cartao" data-testid="cpu-atual">
            <span class="cartao__rotulo">CPU</span>
            <strong class="cartao__valor">{{ pct(u.cpuPercentual) }}</strong>
          </div>
          <div class="cartao" data-testid="memoria-atual">
            <span class="cartao__rotulo">Memória</span>
            <strong class="cartao__valor">{{ pct(u.memoriaPercentual) }}</strong>
          </div>
          <div class="cartao" data-testid="disco-atual">
            <span class="cartao__rotulo">Disco{{ u.discoUnidade ? ' ' + u.discoUnidade : '' }}</span>
            <strong class="cartao__valor">{{ pct(u.discoPercentual) }}</strong>
          </div>
        </div>
        <p class="quando" data-testid="medido">
          Última medição {{ idade(u.coletadaEm) }}.
          @if (!recente()) {
            @if (dispositivo().online) {
              O agente está online mas não mandou medições recentes: veja a aba "Logs do agente".
            } @else {
              Computador offline: o histórico vai até a última medição.
            }
          }
        </p>
      } @else {
        <p class="aviso aviso--info" data-testid="sem-medicoes">
          Este computador ainda não enviou medições. Elas chegam a cada minuto, a partir de 1 minuto depois de o agente
          iniciar.
        </p>
      }
    }

    <div class="barra">
      <mat-button-toggle-group [value]="periodo()" (change)="trocarPeriodo($event.value)" aria-label="Período do histórico"
                               hideSingleSelectionIndicator>
        @for (p of periodos; track p.valor) {
          <mat-button-toggle [value]="p.valor" [attr.data-testid]="'periodo-' + p.valor">{{ p.rotulo }}</mat-button-toggle>
        }
      </mat-button-toggle-group>
      <button mat-button type="button" data-testid="alternar-tabela" (click)="verTabela.set(!verTabela())">
        <mat-icon>{{ verTabela() ? 'show_chart' : 'table_rows' }}</mat-icon>
        {{ verTabela() ? 'Ver gráfico' : 'Ver tabela' }}
      </button>
    </div>

    @if (metricas.isLoading()) {
      <mat-progress-bar mode="indeterminate" />
    }

    @if (metricas.error()) {
      <p class="aviso aviso--erro" role="alert">{{ erro(metricas.error()) }}</p>
    } @else if (dados(); as m) {
      <h3 class="titulo">CPU, memória e disco {{ descricaoPeriodo() }}</h3>
      <ul class="legenda" aria-label="Legenda">
        @for (s of series; track s.chave) {
          <li><span class="chave" [style.background]="s.cor"></span>{{ s.rotulo }}</li>
        }
      </ul>

      @if (m.pontos.length === 0) {
        <p class="vazio" data-testid="sem-pontos">Nenhuma medição neste período.</p>
      } @else if (verTabela()) {
        <div class="tabela-rolagem">
          <table class="tabela" data-testid="tabela-metricas">
            <thead>
              <tr>
                <th scope="col">Quando</th>
                <th scope="col">CPU média</th>
                <th scope="col">CPU pico</th>
                <th scope="col">Memória média</th>
                <th scope="col">Memória pico</th>
                <th scope="col">Disco</th>
              </tr>
            </thead>
            <tbody>
              @for (p of pontosRecentesPrimeiro(); track p.em) {
                <tr>
                  <td>{{ quando(p) }}</td>
                  <td>{{ pct(p.cpuMedia) }}</td>
                  <td>{{ pct(p.cpuMaxima) }}</td>
                  <td>{{ pct(p.memoriaMedia) }}</td>
                  <td>{{ pct(p.memoriaMaxima) }}</td>
                  <td>{{ pct(p.discoMaximo) }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      } @else {
        <!-- Leitura fora da área do desenho: nunca cobre as linhas (a dica flutuante escondia memória e disco). -->
        <div class="leitura" role="status" aria-live="polite">
          @if (selecao(); as s) {
            <div class="dica" data-testid="dica">
              <span class="dica__quando">{{ s.quando }}</span>
              @for (v of s.valores; track v.chave) {
                <span class="dica__linha">
                  <span class="dica__chave" [style.background]="v.cor"></span>
                  <strong>{{ v.texto }}</strong>
                  <span class="dica__rotulo">{{ v.rotulo }}</span>
                </span>
              }
            </div>
          } @else {
            <span class="leitura__ajuda">Passe o mouse sobre o gráfico ou use as setas para ver os valores de cada ponto.</span>
          }
        </div>
        <div class="grafico">
          <svg [attr.viewBox]="'0 0 ' + largura + ' ' + altura" role="img" data-testid="grafico"
               [attr.aria-label]="'Gráfico de linhas de CPU, memória e disco ' + descricaoPeriodo() + ', de 0 a 100%. Use as setas para ler cada ponto, ou abra a tabela.'">
            @for (g of grade; track g.valor) {
              <line class="grade" [attr.x1]="area.x" [attr.x2]="area.x + area.largura" [attr.y1]="g.y" [attr.y2]="g.y" />
              <text class="eixo" [attr.x]="area.x - 6" [attr.y]="g.y + 4" text-anchor="end">{{ g.valor }}%</text>
            }
            @for (t of marcas(); track t.ms) {
              <text class="eixo" [attr.x]="t.x" [attr.y]="altura - 8" text-anchor="middle">{{ t.rotulo }}</text>
            }

            @for (l of linhas(); track l.chave) {
              @for (c of l.caminhos; track $index) {
                <path class="linha" [attr.d]="c" [attr.stroke]="l.cor" [attr.data-serie]="l.chave" />
              }
              @for (p of l.isolados; track $index) {
                <circle class="isolado" [attr.cx]="p.x" [attr.cy]="p.y" r="4" [attr.fill]="l.cor" />
              }
            }

            @for (r of rotulosFinais(); track r.chave) {
              <text class="rotulo-final" [attr.x]="r.x + 8" [attr.y]="r.y + 4" [attr.data-testid]="'rotulo-' + r.chave">
                {{ r.texto }}
              </text>
            }

            @if (selecao(); as s) {
              <line class="mira" [attr.x1]="s.x" [attr.x2]="s.x" [attr.y1]="area.y" [attr.y2]="area.y + area.altura" />
              @for (v of s.valores; track v.chave) {
                @if (v.y !== null) {
                  <circle class="marcador" [attr.cx]="s.x" [attr.cy]="v.y" r="4" [attr.fill]="v.cor" />
                }
              }
            }

            <rect class="alvo" tabindex="0" [attr.x]="area.x" [attr.y]="area.y" [attr.width]="area.largura" [attr.height]="area.altura"
                  data-testid="alvo-grafico" aria-label="Ler os pontos do gráfico"
                  (pointermove)="apontar($event)" (pointerleave)="indiceSelecionado.set(null)"
                  (keydown)="teclar($event)" (blur)="indiceSelecionado.set(null)" />
          </svg>
        </div>
        <p class="nota">
          @if (m.minutosPorPonto > 1) {
            Cada ponto resume {{ resumoPonto(m.minutosPorPonto) }}: a linha mostra a média (o disco, o maior uso), e o
            pico aparece na dica e na tabela.
          }
          A linha é interrompida onde não houve medição. Histórico guardado por 30 dias.
        </p>
      }
    }
  `,
  styles: `
    :host { display: block; padding-top: 12px; }
    .cartoes { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 12px; }
    .cartao { border: 1px solid var(--jp-border); border-radius: 8px; padding: 10px 12px; display: flex; flex-direction: column; gap: 2px; }
    .cartao__rotulo { color: var(--jp-text-muted); font-size: 13px; }
    .cartao__valor { font-size: 22px; font-weight: 600; color: var(--jp-text); }
    .quando { color: var(--jp-text-muted); font-size: 13px; margin: 8px 0 0; }
    .barra { display: flex; align-items: center; justify-content: space-between; gap: 12px; flex-wrap: wrap; margin: 16px 0 8px; }
    .titulo { font-size: 15px; font-weight: 600; margin: 8px 0 4px; }
    .legenda { list-style: none; display: flex; gap: 16px; padding: 0; margin: 0 0 4px; font-size: 13px; color: var(--jp-text); }
    .legenda li { display: flex; align-items: center; gap: 6px; }
    .chave { display: inline-block; width: 14px; height: 2px; border-radius: 1px; }
    .grafico { position: relative; }
    svg { display: block; width: 100%; height: auto; overflow: visible; }
    .grade { stroke: var(--jp-border); stroke-width: 1; }
    .eixo { fill: var(--jp-text-muted); font-size: 11px; }
    .linha { fill: none; stroke-width: 2; stroke-linejoin: round; stroke-linecap: round; }
    .isolado, .marcador { stroke: var(--jp-surface); stroke-width: 2; }
    .rotulo-final { fill: var(--jp-text); font-size: 11px; }
    .mira { stroke: var(--jp-text-muted); stroke-width: 1; }
    .alvo { fill: transparent; cursor: crosshair; outline: none; }
    .alvo:focus-visible { stroke: var(--jp-primary); stroke-width: 1; }
    .leitura { min-height: 22px; display: flex; align-items: center; font-size: 13px; margin-bottom: 4px; }
    .leitura__ajuda { color: var(--jp-text-muted); font-size: 12px; }
    .dica { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 16px; }
    .dica__quando { color: var(--jp-text-muted); }
    .dica__linha { display: inline-flex; align-items: center; gap: 6px; color: var(--jp-text); }
    .dica__chave { display: inline-block; width: 10px; height: 2px; }
    .dica__rotulo { color: var(--jp-text-muted); }
    .nota, .vazio { color: var(--jp-text-muted); font-size: 12px; }
    .tabela-rolagem { max-height: 360px; overflow: auto; border: 1px solid var(--jp-border); border-radius: 6px; }
    .tabela { width: 100%; border-collapse: collapse; font-size: 13px; }
    .tabela th { position: sticky; top: 0; background: var(--jp-content-bg); text-align: left; padding: 6px 8px; font-weight: 600; }
    .tabela td { padding: 6px 8px; border-top: 1px solid var(--jp-border); font-variant-numeric: tabular-nums; }
    @media (max-width: 599.98px) {
      .cartoes { grid-template-columns: 1fr; }
    }
  `,
})
export class MonitoramentoDispositivo {
  private readonly servico = inject(MetricasService);

  readonly dispositivo = input.required<Dispositivo>();

  protected readonly periodos = PERIODOS;
  protected readonly series = SERIES;
  protected readonly largura = LARGURA;
  protected readonly altura = ALTURA;
  protected readonly area = AREA;
  protected readonly grade = [0, 25, 50, 75, 100].map((valor) => ({ valor, y: posicaoY(valor, AREA) }));

  protected readonly periodo = signal<PeriodoMetricas>('1h');
  protected readonly verTabela = signal(false);
  protected readonly indiceSelecionado = signal<number | null>(null);
  private readonly agora = signal(Date.now());

  protected readonly metricas = rxResource({
    params: () => ({ id: this.dispositivo().id, periodo: this.periodo() }),
    stream: ({ params }) => this.servico.obter(params.id, params.periodo),
  });

  constructor() {
    // reload() mantém o gráfico na tela enquanto busca (trocar um parâmetro apagaria o valor e piscaria).
    interval(INTERVALO_ATUALIZACAO_MS)
      .pipe(takeUntilDestroyed(inject(DestroyRef)))
      .subscribe(() => {
        this.agora.set(Date.now());
        this.metricas.reload();
      });
  }

  /** value() lança exceção quando o recurso está em erro: o template e os cálculos leem por aqui. */
  protected readonly dados = computed(() => (this.metricas.hasValue() ? this.metricas.value() : null));

  private readonly pontos = computed(() => this.dados()?.pontos ?? []);
  private readonly limites = computed(() => {
    const m = this.dados();
    return m
      ? { inicio: Date.parse(m.inicio), fim: Date.parse(m.fim), minutos: m.minutosPorPonto }
      : { inicio: 0, fim: 1, minutos: 1 };
  });

  protected readonly descricaoPeriodo = computed(() => PERIODOS.find((p) => p.valor === this.periodo())!.descricao);

  protected readonly recente = computed(() => {
    const ultima = this.dados()?.ultima ?? null;
    return ultima !== null && this.agora() - Date.parse(ultima.coletadaEm) <= IDADE_AMOSTRA_RECENTE_MS;
  });

  protected readonly marcas = computed(() => {
    const { inicio, fim } = this.limites();
    return marcasTempo(inicio, fim, this.periodo()).map((m) => ({ ...m, x: posicaoX(m.ms, inicio, fim, AREA) }));
  });

  protected readonly linhas = computed(() => {
    const { inicio, fim, minutos } = this.limites();
    return SERIES.map((s) => {
      const partes = trechos(this.pontos(), s.valor, inicio, fim, minutos, AREA);
      return {
        chave: s.chave,
        cor: s.cor,
        caminhos: partes.filter((t) => t.length > 1).map(caminhoSvg),
        isolados: partes.filter((t) => t.length === 1).map((t) => t[0]),
        fim: partes.at(-1)?.at(-1) ?? null,
      };
    });
  });

  /** Valor no fim de cada linha, só se não encosta em outro rótulo (senão a legenda e a dica dão conta). */
  protected readonly rotulosFinais = computed(() => {
    const ultimo = this.pontos().at(-1);
    const candidatos = this.linhas()
      .map((l, i) => ({ chave: l.chave, x: l.fim?.x ?? 0, y: l.fim?.y ?? 0, tem: l.fim !== null, valor: ultimo ? SERIES[i].valor(ultimo) : null }))
      .filter((c) => c.tem && c.valor !== null);
    return candidatos
      .filter((c) => candidatos.every((o) => o === c || Math.abs(o.y - c.y) >= DISTANCIA_MINIMA_ROTULOS))
      .map((c) => ({ chave: c.chave, x: c.x, y: c.y, texto: formatarPercentual(c.valor) }));
  });

  protected readonly selecao = computed(() => {
    const indice = this.indiceSelecionado();
    const ponto = indice === null ? undefined : this.pontos()[indice];
    if (!ponto) {
      return null;
    }
    const { inicio, fim, minutos } = this.limites();
    const resumo = minutos > 1;
    return {
      x: posicaoX(instantePonto(ponto, minutos), inicio, fim, AREA),
      quando: this.quando(ponto),
      valores: SERIES.map((s) => {
        const valor = s.valor(ponto);
        const pico = s.chave === 'cpu' ? ponto.cpuMaxima : s.chave === 'memoria' ? ponto.memoriaMaxima : null;
        return {
          chave: s.chave,
          cor: s.cor,
          rotulo: s.rotulo,
          y: valor === null ? null : posicaoY(valor, AREA),
          texto: formatarPercentual(valor) + (resumo && pico !== null ? ` (pico ${formatarPercentual(pico)})` : ''),
        };
      }),
    };
  });

  protected readonly pontosRecentesPrimeiro = computed(() => [...this.pontos()].reverse());

  protected trocarPeriodo(periodo: PeriodoMetricas): void {
    this.indiceSelecionado.set(null);
    this.periodo.set(periodo);
  }

  protected apontar(evento: PointerEvent): void {
    const alvo = evento.currentTarget as SVGGraphicsElement;
    const svg = alvo.ownerSVGElement ?? alvo;
    const caixa = svg.getBoundingClientRect();
    if (caixa.width <= 0) {
      return;
    }
    const x = ((evento.clientX - caixa.left) / caixa.width) * LARGURA;
    const { inicio, fim, minutos } = this.limites();
    const ms = inicio + ((x - AREA.x) / AREA.largura) * (fim - inicio);
    const ponto = pontoMaisProximo(this.pontos(), ms, minutos);
    this.indiceSelecionado.set(ponto ? this.pontos().indexOf(ponto) : null);
  }

  /** Setas percorrem os pontos; Home e End vão às pontas. */
  protected teclar(evento: KeyboardEvent): void {
    const total = this.pontos().length;
    if (total === 0) {
      return;
    }
    const atual = this.indiceSelecionado();
    const proximo: Record<string, number> = {
      ArrowRight: atual === null ? total - 1 : Math.min(atual + 1, total - 1),
      ArrowLeft: atual === null ? total - 1 : Math.max(atual - 1, 0),
      Home: 0,
      End: total - 1,
    };
    if (evento.key in proximo) {
      evento.preventDefault();
      this.indiceSelecionado.set(proximo[evento.key]);
    } else if (evento.key === 'Escape') {
      this.indiceSelecionado.set(null);
    }
  }

  protected quando(ponto: PontoMetrica): string {
    const { minutos } = this.limites();
    const inicio = Date.parse(ponto.em);
    return minutos > 1 ? `${rotuloDataHora(inicio)} a ${rotuloDataHora(inicio + minutos * 60_000).slice(-5)}` : rotuloDataHora(inicio);
  }

  protected resumoPonto(minutos: number): string {
    return minutos >= 60 ? `${minutos / 60} ${minutos === 60 ? 'hora' : 'horas'}` : `${minutos} minutos`;
  }

  protected pct(valor: number | null): string {
    return formatarPercentual(valor);
  }

  protected idade(coletadaEm: string): string {
    return idadeMedicao(coletadaEm, this.agora());
  }

  protected erro(e: unknown): string {
    return mensagemErro(e, 'Não foi possível carregar o monitoramento.');
  }
}
