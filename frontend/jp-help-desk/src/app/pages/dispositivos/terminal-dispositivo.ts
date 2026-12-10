import { DatePipe } from '@angular/common';
import { afterRenderEffect, Component, computed, DestroyRef, ElementRef, inject, input, signal, viewChild } from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Subscription, switchMap, takeWhile, timer } from 'rxjs';
import {
  ComandoRemoto,
  comandoValidoParaShell,
  duracao,
  emAndamento,
  juntarSaidas,
  LIMITES_COMANDO,
  OPCOES_TIMEOUT,
  proximaSequencia,
  rotuloStatus,
  SaidaComando,
  ShellComando,
  tomStatus,
} from '../../models/comando';
import { Dispositivo } from '../../models/dispositivo';
import { AuthService } from '../../services/auth.service';
import { ComandoService } from '../../services/comando.service';
import { mensagemErro } from '../../services/erro-api';

/** Enquanto o comando roda, de quanto em quanto tempo buscar a saída nova. */
export const INTERVALO_SAIDA_MS = 1_000;

/**
 * Aba "Terminal" do detalhe do dispositivo (Remote Management, Fase 3): comandos avulsos de PowerShell ou CMD,
 * com saída ao vivo, cancelamento e histórico. Exige a permissão "Terminal remoto" e o terminal liberado na máquina.
 */
@Component({
  selector: 'app-terminal-dispositivo',
  imports: [DatePipe, MatButtonModule, MatIconModule, MatProgressBarModule],
  template: `
    @if (!podeConsultar()) {
      <p class="aviso aviso--info" data-testid="sem-permissao">
        Você não tem a permissão "Terminal remoto". Um administrador pode concedê-la na tela Usuários.
      </p>
    } @else {
      @if (!dispositivo().terminalRemotoHabilitado) {
        <p class="aviso aviso--info" data-testid="terminal-bloqueado">
          O terminal remoto não está liberado neste computador. Quem libera é o administrador da máquina, na instalação
          (TERMINAL_REMOTO=1) ou com <code>JpHelpDesk.Agent.exe terminal-remoto habilitar</code>.
        </p>
      } @else if (!podeExecutar()) {
        <p class="aviso aviso--info" data-testid="so-leitura">
          Você vê o histórico como administrador, mas não tem a permissão "Terminal remoto" para executar comandos.
        </p>
      } @else {
        <form class="form" (submit)="$event.preventDefault(); executar()">
          <div class="form__linha">
            <div class="shells" role="radiogroup" aria-label="Interpretador">
              @for (opcao of shells; track opcao.valor) {
                <label class="shell" [class.shell--ativo]="shell() === opcao.valor">
                  <input type="radio" name="shell" [value]="opcao.valor" [checked]="shell() === opcao.valor"
                         (change)="shell.set(opcao.valor)" [attr.data-testid]="'shell-' + opcao.valor" />
                  {{ opcao.rotulo }}
                </label>
              }
            </div>
            <label class="campo-curto">
              Tempo limite
              <select [value]="timeout()" (change)="timeout.set(+$any($event.target).value)" data-testid="timeout">
                @for (opcao of opcoesTimeout; track opcao.valor) {
                  <option [value]="opcao.valor" [selected]="opcao.valor === timeout()">{{ opcao.rotulo }}</option>
                }
              </select>
            </label>
          </div>

          <textarea class="entrada mono" rows="3" spellcheck="false" aria-label="Comando" data-testid="comando"
                    [placeholder]="shell() === 'CMD' ? 'ipconfig /all' : 'Get-Service Spooler | Restart-Service -PassThru'"
                    [maxLength]="limites.caracteresComando" [value]="texto()" (input)="texto.set($any($event.target).value)"
                    (keydown.control.enter)="executar()"></textarea>
          <input class="entrada" type="text" aria-label="Motivo" data-testid="motivo"
                 placeholder="Motivo (ex.: Chamado #123 — impressora parada)" [maxLength]="limites.motivoMaximo"
                 [value]="motivo()" (input)="motivo.set($any($event.target).value)" />

          <div class="form__acoes">
            <span class="dica">
              Executa como SYSTEM no computador. Comando, motivo e saída ficam registrados. Ctrl+Enter executa.
              @if (shell() === 'CMD') { No CMD, uma linha só (use &amp; para encadear). }
            </span>
            <button mat-flat-button type="submit" data-testid="executar" [disabled]="!podeEnviar()">
              <mat-icon>play_arrow</mat-icon> Executar
            </button>
          </div>
          @if (!dispositivo().online || !dispositivo().ativo) {
            <p class="dica" data-testid="offline">O computador precisa estar online para receber comandos.</p>
          }
        </form>
      }

      @if (erroEnvio(); as erro) {
        <p class="aviso aviso--erro" role="alert" data-testid="erro-envio">{{ erro }}</p>
      }

      @if (selecionado(); as c) {
        <section class="resultado" data-testid="resultado">
          <div class="resultado__cabecalho">
            <span class="status" [class]="'status--' + tom(c)" data-testid="status">{{ rotulo(c) }}</span>
            <code class="resultado__comando">{{ c.shell === 'CMD' ? 'CMD' : 'PS' }}&gt;&nbsp;{{ c.comando }}</code>
            @if (andamento(c) && podeExecutar()) {
              <button mat-stroked-button type="button" data-testid="cancelar" [disabled]="cancelando()" (click)="cancelar()">
                <mat-icon>stop</mat-icon> Cancelar
              </button>
            }
          </div>
          @if (andamento(c)) {
            <mat-progress-bar mode="indeterminate" />
          }
          <pre #console class="console mono" data-testid="saida">@for (s of saidas(); track s.sequencia) {<span [class.console__erro]="s.fluxo === 'ERRO'">{{ s.texto }}</span>}@if (saidas().length === 0 && !andamento(c)) {<span class="console__vazio">(sem saída)</span>}</pre>
          @if (c.saidaTruncada) {
            <p class="aviso aviso--info">A saída passou de 1 milhão de caracteres e foi cortada.</p>
          }
          @if (c.mensagem) {
            <p class="dica" data-testid="mensagem">{{ c.mensagem }}</p>
          }
          <p class="sec">
            {{ c.usuario.nome }} · {{ c.solicitadoEm | date: 'dd/MM/yyyy HH:mm:ss' }} · duração {{ tempo(c) }}
            · motivo: {{ c.motivo }}
            @if (c.canceladoPor) { · cancelado por {{ c.canceladoPor.nome }} }
          </p>
        </section>
      }

      <h3>Histórico</h3>
      @if (historico.isLoading() && !historico.hasValue()) {
        <mat-progress-bar mode="indeterminate" />
      }
      @if (historico.error()) {
        <p class="aviso aviso--erro" role="alert">{{ erro(historico.error()) }}</p>
      } @else if (historico.hasValue()) {
        <ul class="historico">
          @for (c of historico.value().itens; track c.id) {
            <li>
              <button type="button" class="historico__item" [class.historico__item--ativo]="selecionado()?.id === c.id"
                      (click)="ver(c)" data-testid="item-historico">
                <span class="status status--pequeno" [class]="'status--' + tom(c)">{{ rotulo(c) }}</span>
                <code class="historico__comando">{{ c.comando }}</code>
                <span class="sec">{{ c.usuario.nome }} · {{ c.solicitadoEm | date: 'dd/MM HH:mm' }}</span>
              </button>
            </li>
          } @empty {
            <p class="vazio">Nenhum comando executado neste computador.</p>
          }
        </ul>
      }
    }
  `,
  styles: `
    .form { display: flex; flex-direction: column; gap: 8px; margin-top: 12px; }
    .form__linha { display: flex; gap: 12px; align-items: center; justify-content: space-between; flex-wrap: wrap; }
    .form__acoes { display: flex; gap: 12px; align-items: center; justify-content: space-between; }
    .shells { display: inline-flex; border: 1px solid var(--jp-border); border-radius: 6px; overflow: hidden; }
    .shell { padding: 6px 14px; cursor: pointer; font-size: 13px; }
    .shell input { position: absolute; opacity: 0; pointer-events: none; }
    .shell--ativo { background: var(--mat-sys-primary); color: var(--mat-sys-on-primary); }
    .shell:focus-within { outline: 2px solid var(--mat-sys-primary); outline-offset: -2px; }
    .campo-curto { display: inline-flex; gap: 8px; align-items: center; font-size: 13px; color: var(--jp-text-muted); }
    .campo-curto select { font: inherit; padding: 4px 6px; border: 1px solid var(--jp-border); border-radius: 6px; }
    .entrada { width: 100%; box-sizing: border-box; padding: 8px 10px; border: 1px solid var(--jp-border); border-radius: 6px; font: inherit; }
    textarea.entrada { resize: vertical; min-height: 64px; }
    .mono { font-family: ui-monospace, Consolas, monospace; font-size: 13px; }
    .dica { color: var(--jp-text-muted); font-size: 12px; margin: 0; }
    .sec { color: var(--jp-text-muted); font-size: 12px; }
    .resultado { margin-top: 16px; }
    .resultado__cabecalho { display: flex; gap: 10px; align-items: center; flex-wrap: wrap; margin-bottom: 6px; }
    .resultado__comando { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 13px; }
    .console {
      margin: 0; padding: 10px 12px; min-height: 80px; max-height: 360px; overflow: auto;
      background: #0f172a; color: #e2e8f0; border-radius: 6px; white-space: pre-wrap; word-break: break-word;
    }
    .console__erro { color: #fca5a5; }
    .console__vazio { color: #94a3b8; font-style: italic; }
    .status { display: inline-block; padding: 2px 8px; border-radius: 999px; font-size: 12px; font-weight: 600; white-space: nowrap; }
    .status--pequeno { font-size: 11px; padding: 1px 6px; }
    .status--ok { background: #dcfce7; color: #166534; }
    .status--erro { background: #fee2e2; color: #991b1b; }
    .status--aviso { background: #fef3c7; color: #92400e; }
    .status--andamento { background: #dbeafe; color: #1e40af; }
    h3 { font-size: 15px; font-weight: 600; margin: 20px 0 8px; }
    .historico { list-style: none; margin: 0; padding: 0; }
    .historico__item {
      display: flex; gap: 8px; align-items: center; width: 100%; padding: 8px 6px; border: 0; border-bottom: 1px solid var(--jp-border);
      background: none; font: inherit; text-align: left; cursor: pointer; color: inherit;
    }
    .historico__item:hover, .historico__item--ativo { background: var(--jp-content-bg); }
    .historico__comando { flex: 1; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-size: 13px; }
    .vazio { color: var(--jp-text-muted); font-size: 13px; }
    @media (max-width: 599.98px) {
      .form__acoes { flex-direction: column; align-items: stretch; }
      .historico__item { flex-wrap: wrap; }
      .historico__comando { flex-basis: 100%; order: 3; }
    }
  `,
})
export class TerminalDispositivo {
  readonly dispositivo = input.required<Dispositivo>();

  private readonly auth = inject(AuthService);
  private readonly comandos = inject(ComandoService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly console = viewChild<ElementRef<HTMLElement>>('console');
  private acompanhamento?: Subscription;

  protected readonly limites = LIMITES_COMANDO;
  protected readonly opcoesTimeout = OPCOES_TIMEOUT;
  protected readonly shells: readonly { valor: ShellComando; rotulo: string }[] = [
    { valor: 'POWERSHELL', rotulo: 'PowerShell' },
    { valor: 'CMD', rotulo: 'CMD' },
  ];

  /** A permissão pode ter mudado depois do login: a aba sempre confere com a API (que decide de qualquer forma). */
  protected readonly podeExecutar = computed(() => {
    const usuario = this.auth.usuario();
    return !!usuario?.terminalRemoto && (usuario.perfil === 'ADMIN' || usuario.perfil === 'TECNICO');
  });
  protected readonly podeConsultar = computed(() => this.podeExecutar() || this.auth.perfil() === 'ADMIN');

  protected readonly shell = signal<ShellComando>('POWERSHELL');
  protected readonly texto = signal('');
  protected readonly motivo = signal('');
  protected readonly timeout = signal<number>(LIMITES_COMANDO.timeoutPadrao);
  protected readonly enviando = signal(false);
  protected readonly cancelando = signal(false);
  protected readonly erroEnvio = signal<string | null>(null);

  protected readonly selecionado = signal<ComandoRemoto | null>(null);
  protected readonly saidas = signal<SaidaComando[]>([]);

  protected readonly podeEnviar = computed(() => {
    const d = this.dispositivo();
    const texto = this.texto().trim();
    const atual = this.selecionado();
    return (
      this.podeExecutar() &&
      d.ativo &&
      d.online &&
      d.terminalRemotoHabilitado &&
      !this.enviando() &&
      !(atual && emAndamento(atual.status)) &&
      texto.length > 0 &&
      comandoValidoParaShell(this.shell(), texto) &&
      this.motivo().trim().length >= LIMITES_COMANDO.motivoMinimo
    );
  });

  protected readonly historico = rxResource({
    // Sem permissão de consulta não chama a API (que responderia 403).
    params: () => (this.podeConsultar() ? this.dispositivo().id : undefined),
    stream: ({ params }) => this.comandos.listar(params, { tamanhoPagina: 10 }),
  });

  constructor() {
    this.auth.recarregarUsuario().pipe(takeUntilDestroyed()).subscribe({ error: () => undefined });

    // A saída nova aparece no fim do console: rola junto, como um terminal.
    afterRenderEffect(() => {
      this.saidas();
      const elemento = this.console()?.nativeElement;
      if (elemento) {
        elemento.scrollTop = elemento.scrollHeight;
      }
    });
  }

  protected executar(): void {
    if (!this.podeEnviar()) {
      return;
    }

    const id = this.dispositivo().id;
    this.enviando.set(true);
    this.erroEnvio.set(null);

    this.comandos
      .executar(id, {
        shell: this.shell(),
        comando: this.texto().trim(),
        motivo: this.motivo().trim(),
        timeoutSegundos: this.timeout(),
      })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (comando) => {
          this.enviando.set(false);
          this.mostrar(comando, []);
          this.historico.reload();
        },
        error: (erro: unknown) => {
          this.enviando.set(false);
          this.erroEnvio.set(mensagemErro(erro));
        },
      });
  }

  protected cancelar(): void {
    const atual = this.selecionado();
    if (!atual) {
      return;
    }

    this.cancelando.set(true);
    this.comandos
      .cancelar(this.dispositivo().id, atual.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => this.cancelando.set(false),
        error: (erro: unknown) => {
          this.cancelando.set(false);
          this.erroEnvio.set(mensagemErro(erro));
        },
      });
  }

  /** Abre um comando do histórico (com a saída completa; se ainda estiver rodando, acompanha). */
  protected ver(comando: ComandoRemoto): void {
    this.erroEnvio.set(null);
    this.mostrar(comando, []);
  }

  /** Mostra o comando e busca a saída; enquanto estiver em andamento, continua buscando só o que é novo. */
  private mostrar(comando: ComandoRemoto, saidas: SaidaComando[]): void {
    this.acompanhamento?.unsubscribe();
    this.selecionado.set(comando);
    this.saidas.set(saidas);
    this.cancelando.set(false);

    const id = this.dispositivo().id;
    this.acompanhamento = timer(0, INTERVALO_SAIDA_MS)
      .pipe(
        switchMap(() => this.comandos.obter(id, comando.id, proximaSequencia(this.saidas()))),
        takeWhile((resposta) => emAndamento(resposta.comando.status), true),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (resposta) => {
          this.saidas.update((atuais) => juntarSaidas(atuais, resposta.saidas));
          this.selecionado.set(resposta.comando);
          if (!emAndamento(resposta.comando.status)) {
            this.historico.reload();
          }
        },
        error: (erro: unknown) => this.erroEnvio.set(mensagemErro(erro)),
      });
  }

  protected andamento(comando: ComandoRemoto): boolean {
    return emAndamento(comando.status);
  }

  protected tom(comando: ComandoRemoto): string {
    return tomStatus(comando);
  }

  protected rotulo(comando: ComandoRemoto): string {
    return rotuloStatus(comando);
  }

  protected tempo(comando: ComandoRemoto): string {
    return duracao(comando.iniciadoEm, comando.finalizadoEm);
  }

  protected erro(erro: unknown): string {
    return mensagemErro(erro);
  }
}
