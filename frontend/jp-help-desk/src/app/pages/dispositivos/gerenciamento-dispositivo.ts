import { DatePipe } from '@angular/common';
import { Component, computed, inject, input, signal } from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Observable } from 'rxjs';
import { ServicoMonitorado } from '../../models/alertas';
import { Dispositivo } from '../../models/dispositivo';
import {
  AcaoServico,
  acoesPossiveis,
  filtrarProcessos,
  filtrarServicos,
  formatarCpu,
  formatarMemoria,
  MOTIVO_MAXIMO_GERENCIAMENTO,
  MOTIVO_MINIMO_GERENCIAMENTO,
  OrdemProcessos,
  Processo,
  ResultadoAcaoGerenciamento,
  ROTULO_ACAO_SERVICO,
  rotuloEstadoServico,
  rotuloInicializacao,
  Servico,
  tomEstadoServico,
} from '../../models/gerenciamento';
import { AlertasService } from '../../services/alertas.service';
import { AuthService } from '../../services/auth.service';
import { mensagemErro } from '../../services/erro-api';
import { GerenciamentoService } from '../../services/gerenciamento.service';

/** Ação escolhida, esperando o motivo e a confirmação. */
type AcaoPendente =
  | { tipo: 'processo'; processo: Processo }
  | { tipo: 'servico'; servico: Servico; acao: AcaoServico };

/**
 * Aba "Processos e serviços" do detalhe do dispositivo (Remote Management, Fase 5 — ADR-020). As listas são lidas do
 * computador na hora (só leitura, para a equipe). Encerrar processo e iniciar/parar/reiniciar serviço pedem a permissão
 * "Gerenciamento remoto", a trava liberada na máquina, um motivo e uma confirmação.
 */
@Component({
  selector: 'app-gerenciamento-dispositivo',
  imports: [DatePipe, MatButtonModule, MatIconModule, MatProgressBarModule, MatTooltipModule],
  template: `
    @if (!dispositivo().online || !dispositivo().ativo) {
      <p class="aviso aviso--info" data-testid="offline">O computador precisa estar online para mostrar processos e serviços.</p>
    } @else {
      <div class="barra">
        <div class="visoes" role="radiogroup" aria-label="Mostrar">
          <label class="visao" [class.visao--ativa]="visao() === 'processos'">
            <input type="radio" name="visao" [checked]="visao() === 'processos'" (change)="trocar('processos')" data-testid="visao-processos" />
            Processos
          </label>
          <label class="visao" [class.visao--ativa]="visao() === 'servicos'">
            <input type="radio" name="visao" [checked]="visao() === 'servicos'" (change)="trocar('servicos')" data-testid="visao-servicos" />
            Serviços
          </label>
        </div>
        <input class="entrada busca" type="search" aria-label="Filtrar" data-testid="busca"
               [placeholder]="visao() === 'processos' ? 'Filtrar por nome, PID ou usuário' : 'Filtrar por nome'"
               [value]="busca()" (input)="busca.set($any($event.target).value)" />
        @if (visao() === 'processos') {
          <label class="campo-curto">
            Ordenar
            <select [value]="ordem()" (change)="ordem.set($any($event.target).value)" data-testid="ordem">
              <option value="cpu">CPU</option>
              <option value="memoria">Memória</option>
              <option value="nome">Nome</option>
            </select>
          </label>
        } @else {
          <label class="check">
            <input type="checkbox" [checked]="soEmExecucao()" (change)="soEmExecucao.set($any($event.target).checked)" data-testid="so-em-execucao" />
            Só em execução
          </label>
        }
        <button mat-stroked-button type="button" (click)="atualizar()" [disabled]="carregando()" data-testid="atualizar">
          <mat-icon>refresh</mat-icon> Atualizar
        </button>
      </div>

      @if (!podeAgir()) {
        <p class="dica" data-testid="so-leitura">
          Só leitura: encerrar processos e mexer em serviços pede a permissão "Gerenciamento remoto" (concedida por um administrador).
        </p>
      } @else if (!dispositivo().gerenciamentoRemotoHabilitado) {
        <p class="dica" data-testid="gerenciamento-bloqueado">
          Só leitura: o gerenciamento não está liberado neste computador. Quem libera é o administrador da máquina, na instalação
          (GERENCIAMENTO_REMOTO=1) ou com <code>JpHelpDesk.Agent.exe gerenciamento-remoto habilitar</code>.
        </p>
      }

      @if (pendente(); as p) {
        <form class="confirmacao" data-testid="confirmacao" (submit)="$event.preventDefault(); confirmar()">
          <strong data-testid="confirmacao-titulo">{{ tituloPendente() }}</strong>
          @if (p.tipo === 'servico' && p.acao !== 'INICIAR') {
            <span class="dica">Serviços que dependem dele também param. Quem estiver usando o computador pode perceber.</span>
          }
          @if (p.tipo === 'processo') {
            <span class="dica">O programa fecha sem salvar. Confira com o usuário antes.</span>
          }
          <input class="entrada" type="text" aria-label="Motivo" data-testid="motivo" placeholder="Motivo (ex.: Chamado #123 — fila de impressão travada)"
                 [maxLength]="motivoMaximo" [value]="motivo()" (input)="motivo.set($any($event.target).value)" />
          <div class="confirmacao__acoes">
            <button mat-button type="button" (click)="pendente.set(null)" [disabled]="enviando()" data-testid="desistir">Cancelar</button>
            <button mat-flat-button type="submit" [disabled]="!podeConfirmar()" data-testid="confirmar">Confirmar</button>
          </div>
          @if (enviando()) {
            <mat-progress-bar mode="indeterminate" />
          }
        </form>
      }

      @if (resultado(); as r) {
        <p class="aviso" [class]="r.sucesso ? 'aviso--sucesso' : 'aviso--erro'" role="status" data-testid="resultado">{{ r.mensagem }}</p>
      }
      @if (erroAcao(); as erro) {
        <p class="aviso aviso--erro" role="alert" data-testid="erro-acao">{{ erro }}</p>
      }

      @if (carregando()) {
        <mat-progress-bar mode="indeterminate" />
      }

      @if (visao() === 'processos') {
        @if (processos.error()) {
          <p class="aviso aviso--erro" role="alert" data-testid="erro-lista">{{ erro(processos.error()) }}</p>
        } @else if (processos.hasValue()) {
          <p class="dica">{{ processosVisiveis().length }} de {{ processos.value().processos.length }} processos · lidos às
            {{ processos.value().lidaEm | date: 'HH:mm:ss' }}</p>
          <div class="tabela-rolagem">
            <table class="tabela" data-testid="tabela-processos">
              <thead>
                <tr><th>Nome</th><th>PID</th><th>Usuário</th><th class="num">CPU</th><th class="num">Memória</th><th></th></tr>
              </thead>
              <tbody>
                @for (p of processosVisiveis(); track p.pid) {
                  <tr>
                    <td class="mono">{{ p.nome }}</td>
                    <td class="mono">{{ p.pid }}</td>
                    <td>{{ p.usuario ?? '–' }} @if (p.sessaoId > 0) { <span class="secundario">· sessão {{ p.sessaoId }}</span> }</td>
                    <td class="num">{{ cpu(p.cpuPercentual) }}</td>
                    <td class="num">{{ memoria(p.memoriaBytes) }}</td>
                    <td class="acoes">
                      @if (podeAgirAqui()) {
                        <button mat-icon-button type="button" (click)="escolherProcesso(p)" [attr.data-testid]="'encerrar-' + p.pid"
                                matTooltip="Encerrar" [attr.aria-label]="'Encerrar ' + p.nome + ' (PID ' + p.pid + ')'">
                          <mat-icon>cancel</mat-icon>
                        </button>
                      }
                    </td>
                  </tr>
                } @empty {
                  <tr><td colspan="6" class="vazio">Nenhum processo com esse filtro.</td></tr>
                }
              </tbody>
            </table>
          </div>
        }
      } @else {
        @if (servicos.error()) {
          <p class="aviso aviso--erro" role="alert" data-testid="erro-lista">{{ erro(servicos.error()) }}</p>
        } @else if (servicos.hasValue()) {
          <p class="dica">{{ servicosVisiveis().length }} de {{ servicos.value().servicos.length }} serviços · lidos às
            {{ servicos.value().lidaEm | date: 'HH:mm:ss' }}
            @if (monitorados.hasValue()) { · {{ monitorados.value().length }} {{ monitorados.value().length === 1 ? 'monitorado' : 'monitorados' }} (alerta e chamado se pararem) }</p>
          @if (erroMonitoramento(); as falha) { <p class="aviso aviso--erro" role="alert" data-testid="erro-monitorar">{{ falha }}</p> }
          <div class="tabela-rolagem">
            <table class="tabela" data-testid="tabela-servicos">
              <thead>
                <tr><th>Serviço</th><th>Estado</th><th>Inicialização</th><th>Alerta</th><th></th></tr>
              </thead>
              <tbody>
                @for (s of servicosVisiveis(); track s.nome) {
                  <tr>
                    <td>{{ s.nomeExibicao }} <span class="secundario mono">{{ s.nome }}</span></td>
                    <td><span class="estado" [class]="'estado--' + tom(s)">{{ rotuloEstado(s) }}</span></td>
                    <td>{{ rotuloInicio(s) }}</td>
                    <td class="acoes">
                      @let vigiado = monitorado(s);
                      <button mat-icon-button type="button" (click)="alternarMonitoramento(s)" [disabled]="monitorando()"
                              [class.monitorado]="!!vigiado" [attr.aria-pressed]="!!vigiado" [attr.data-testid]="'monitorar-' + s.nome"
                              [matTooltip]="vigiado ? 'Deixar de monitorar (sem alerta se parar)' : 'Monitorar: alerta e chamado se parar'"
                              [attr.aria-label]="(vigiado ? 'Deixar de monitorar ' : 'Monitorar ') + s.nomeExibicao">
                        <mat-icon>{{ vigiado ? 'notifications_active' : 'notifications_none' }}</mat-icon>
                      </button>
                    </td>
                    <td class="acoes">
                      @if (podeAgirAqui()) {
                        @for (acao of acoes(s); track acao) {
                          <button mat-icon-button type="button" (click)="escolherServico(s, acao)" [attr.data-testid]="acao.toLowerCase() + '-' + s.nome"
                                  [matTooltip]="rotuloAcao[acao]" [attr.aria-label]="rotuloAcao[acao] + ' ' + s.nomeExibicao">
                            <mat-icon>{{ iconeAcao[acao] }}</mat-icon>
                          </button>
                        }
                      }
                    </td>
                  </tr>
                } @empty {
                  <tr><td colspan="5" class="vazio">Nenhum serviço com esse filtro.</td></tr>
                }
              </tbody>
            </table>
          </div>
        }
      }
    }
  `,
  styles: `
    :host { display: block; padding-top: 12px; }
    .barra { display: flex; flex-wrap: wrap; gap: 8px 12px; align-items: center; }
    .visoes { display: inline-flex; border: 1px solid var(--jp-border); border-radius: 8px; overflow: hidden; }
    .visao { padding: 6px 12px; cursor: pointer; font-size: 14px; }
    .visao input { position: absolute; opacity: 0; pointer-events: none; }
    .visao--ativa { background: var(--jp-primary); color: #fff; }
    .visao:has(input:focus-visible) { outline: 2px solid var(--jp-primary); outline-offset: -2px; }
    .busca { flex: 1 1 200px; min-width: 160px; }
    .entrada { padding: 8px 10px; border: 1px solid var(--jp-border); border-radius: 6px; font: inherit; background: transparent; color: inherit; }
    .campo-curto, .check { display: inline-flex; align-items: center; gap: 6px; font-size: 14px; }
    .dica { color: var(--jp-text-muted); font-size: 13px; margin: 8px 0; }
    .confirmacao { display: flex; flex-direction: column; gap: 8px; margin: 12px 0; padding: 12px; border: 1px solid var(--jp-border); border-radius: 8px; }
    .confirmacao__acoes { display: flex; justify-content: flex-end; gap: 8px; }
    .tabela-rolagem { max-height: 48vh; overflow: auto; }
    .tabela { width: 100%; border-collapse: collapse; font-size: 14px; }
    .tabela th { position: sticky; top: 0; background: var(--jp-surface); text-align: left; font-weight: 600; }
    .tabela th, .tabela td { padding: 6px 8px; border-bottom: 1px solid var(--jp-border); vertical-align: middle; }
    .num { text-align: right; white-space: nowrap; }
    .acoes { text-align: right; white-space: nowrap; }
    .acoes { width: 1%; }
    .mono { font-family: ui-monospace, Consolas, monospace; font-size: 13px; }
    .secundario { color: var(--jp-text-muted); font-size: 12px; margin-left: 4px; }
    .vazio { color: var(--jp-text-muted); text-align: center; }
    .estado { padding: 2px 8px; border-radius: 10px; font-size: 12px; white-space: nowrap; }
    .estado--ok { background: var(--jp-status-resolvido-bg); color: var(--jp-status-resolvido-fg); }
    .estado--neutro { background: var(--jp-status-fechado-bg); color: var(--jp-status-fechado-fg); }
    .estado--transicao { background: var(--jp-status-em-atendimento-bg); color: var(--jp-status-em-atendimento-fg); }
    .aviso--sucesso { background: var(--jp-status-resolvido-bg); color: var(--jp-status-resolvido-fg); margin: 8px 0; }
    .aviso--erro { margin: 8px 0; }
    .monitorado { color: var(--jp-primary); }
  `,
})
export class GerenciamentoDispositivo {
  readonly dispositivo = input.required<Dispositivo>();

  private readonly gerenciamento = inject(GerenciamentoService);
  private readonly alertas = inject(AlertasService);
  private readonly auth = inject(AuthService);

  protected readonly visao = signal<'processos' | 'servicos'>('processos');
  protected readonly busca = signal('');
  protected readonly ordem = signal<OrdemProcessos>('cpu');
  protected readonly soEmExecucao = signal(false);

  protected readonly pendente = signal<AcaoPendente | null>(null);
  protected readonly motivo = signal('');
  protected readonly enviando = signal(false);
  protected readonly resultado = signal<ResultadoAcaoGerenciamento | null>(null);
  protected readonly erroAcao = signal<string | null>(null);

  protected readonly motivoMaximo = MOTIVO_MAXIMO_GERENCIAMENTO;
  protected readonly rotuloAcao = ROTULO_ACAO_SERVICO;
  protected readonly iconeAcao: Record<AcaoServico, string> = { INICIAR: 'play_arrow', PARAR: 'stop', REINICIAR: 'restart_alt' };

  /** A permissão pode ter mudado depois do login: a aba confere com a API ao abrir (que decide de qualquer forma). */
  protected readonly podeAgir = computed(() => {
    const usuario = this.auth.usuario();
    return !!usuario?.gerenciamentoRemoto && (usuario.perfil === 'ADMIN' || usuario.perfil === 'TECNICO');
  });

  protected readonly podeAgirAqui = computed(() => this.podeAgir() && this.dispositivo().gerenciamentoRemotoHabilitado);

  private readonly online = computed(() => (this.dispositivo().online && this.dispositivo().ativo ? this.dispositivo().id : undefined));

  // Cada lista só é lida quando a visão dela está aberta (a de processos mede a CPU por ~1 s no computador).
  protected readonly processos = rxResource({
    params: () => (this.visao() === 'processos' ? this.online() : undefined),
    stream: ({ params }) => this.gerenciamento.processos(params),
  });

  protected readonly servicos = rxResource({
    params: () => (this.visao() === 'servicos' ? this.online() : undefined),
    stream: ({ params }) => this.gerenciamento.servicos(params),
  });

  /**
   * Serviços monitorados (Fase 5d): "Monitorar" só lê o estado a cada minuto, por isso vale para toda a equipe, sem a
   * permissão nem a trava de gerenciamento, que são para agir.
   */
  protected readonly monitorados = rxResource({
    params: () => (this.visao() === 'servicos' ? this.online() : undefined),
    stream: ({ params }) => this.alertas.servicosMonitorados(params),
  });

  protected readonly monitorando = signal(false);
  protected readonly erroMonitoramento = signal<string | null>(null);

  protected readonly carregando = computed(() =>
    this.visao() === 'processos' ? this.processos.isLoading() : this.servicos.isLoading(),
  );

  protected readonly processosVisiveis = computed(() =>
    this.processos.hasValue() ? filtrarProcessos(this.processos.value().processos, this.busca(), this.ordem()) : [],
  );

  protected readonly servicosVisiveis = computed(() =>
    this.servicos.hasValue() ? filtrarServicos(this.servicos.value().servicos, this.busca(), this.soEmExecucao()) : [],
  );

  protected readonly tituloPendente = computed(() => {
    const p = this.pendente();
    if (!p) {
      return '';
    }
    return p.tipo === 'processo'
      ? `Encerrar "${p.processo.nome}" (PID ${p.processo.pid})?`
      : `${ROTULO_ACAO_SERVICO[p.acao]} o serviço "${p.servico.nomeExibicao}"?`;
  });

  protected readonly podeConfirmar = computed(
    () => !!this.pendente() && !this.enviando() && this.motivo().trim().length >= MOTIVO_MINIMO_GERENCIAMENTO,
  );

  constructor() {
    this.auth.recarregarUsuario().pipe(takeUntilDestroyed()).subscribe({ error: () => undefined });
  }

  protected trocar(visao: 'processos' | 'servicos'): void {
    this.visao.set(visao);
    this.busca.set('');
    this.pendente.set(null);
    this.resultado.set(null);
    this.erroAcao.set(null);
  }

  protected atualizar(): void {
    if (this.visao() === 'processos') {
      this.processos.reload();
    } else {
      this.servicos.reload();
    }
  }

  protected escolherProcesso(processo: Processo): void {
    this.escolher({ tipo: 'processo', processo });
  }

  protected escolherServico(servico: Servico, acao: AcaoServico): void {
    this.escolher({ tipo: 'servico', servico, acao });
  }

  protected confirmar(): void {
    const p = this.pendente();
    if (!p || !this.podeConfirmar()) {
      return;
    }

    const id = this.dispositivo().id;
    const motivo = this.motivo().trim();
    const pedido: Observable<ResultadoAcaoGerenciamento> =
      p.tipo === 'processo'
        ? this.gerenciamento.encerrarProcesso(id, p.processo.pid, { nome: p.processo.nome, iniciadoEm: p.processo.iniciadoEm, motivo })
        : this.gerenciamento.alterarServico(id, p.servico.nome, p.acao, motivo);

    this.enviando.set(true);
    pedido.subscribe({
      next: (resultado) => {
        this.enviando.set(false);
        this.pendente.set(null);
        this.resultado.set(resultado);
        this.atualizar(); // a lista mostra o efeito (ou que nada mudou)
      },
      error: (erro: unknown) => {
        this.enviando.set(false);
        this.erroAcao.set(mensagemErro(erro));
      },
    });
  }

  /** O Windows não diferencia maiúsculas no nome do serviço; a API também não. */
  protected monitorado(servico: Servico): ServicoMonitorado | undefined {
    const nome = servico.nome.toLowerCase();
    return this.monitorados.hasValue() ? this.monitorados.value().find((m) => m.nome.toLowerCase() === nome) : undefined;
  }

  protected alternarMonitoramento(servico: Servico): void {
    if (this.monitorando()) {
      return;
    }
    const id = this.dispositivo().id;
    const atual = this.monitorado(servico);
    const pedido: Observable<unknown> = atual
      ? this.alertas.deixarDeMonitorar(id, atual.id)
      : this.alertas.monitorar(id, servico.nome, servico.nomeExibicao);

    this.monitorando.set(true);
    this.erroMonitoramento.set(null);
    pedido.subscribe({
      next: () => {
        this.monitorando.set(false);
        this.monitorados.reload();
      },
      error: (erro: unknown) => {
        this.monitorando.set(false);
        this.erroMonitoramento.set(mensagemErro(erro));
      },
    });
  }

  protected acoes(servico: Servico): AcaoServico[] {
    return acoesPossiveis(servico);
  }

  protected cpu(percentual: number): string {
    return formatarCpu(percentual);
  }

  protected memoria(bytes: number): string {
    return formatarMemoria(bytes);
  }

  protected tom(servico: Servico): string {
    return tomEstadoServico(servico.estado);
  }

  protected rotuloEstado(servico: Servico): string {
    return rotuloEstadoServico(servico.estado);
  }

  protected rotuloInicio(servico: Servico): string {
    return rotuloInicializacao(servico.inicializacao);
  }

  protected erro(erro: unknown): string {
    return mensagemErro(erro);
  }

  private escolher(acao: AcaoPendente): void {
    this.pendente.set(acao);
    this.motivo.set('');
    this.resultado.set(null);
    this.erroAcao.set(null);
  }
}
