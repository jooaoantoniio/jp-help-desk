import { DatePipe } from '@angular/common';
import { Component, computed, DestroyRef, effect, ElementRef, inject, input, signal, viewChild } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Dispositivo, SessaoWindows } from '../../models/dispositivo';
import {
  MENSAGEM_CTRL_ALT_DEL,
  MENSAGEM_SOLTAR_TUDO,
  mensagemBotao,
  mensagemMover,
  mensagensRoda,
  mensagemTecla,
  PontoNormalizado,
  pontoNoVideo,
} from '../../models/entrada-remota';
import {
  LIMITES_SESSAO,
  rotuloStatusSessao,
  SessaoRemota,
  sessaoEmAndamento,
  tomStatusSessao,
} from '../../models/sessao-remota';
import { AcessoRemotoService } from '../../services/acesso-remoto.service';
import { AuthService } from '../../services/auth.service';
import { mensagemErro } from '../../services/erro-api';

/**
 * Aba "Acesso remoto" do detalhe do dispositivo (Remote Management, Fase 4): pede para ver — ou ver e controlar —
 * a tela do computador. O usuário da máquina precisa permitir; enquanto a sessão dura, ele vê uma barra com o nome do
 * técnico, um botão "Encerrar" e, com controle, um "Só ver" que tira o mouse e o teclado do técnico. Sem acesso oculto.
 */
@Component({
  selector: 'app-acesso-remoto-dispositivo',
  imports: [DatePipe, MatButtonModule, MatIconModule, MatProgressBarModule],
  template: `
    @if (!dispositivo().ativo) {
      <p class="aviso aviso--info">Dispositivo revogado: não aceita acesso remoto.</p>
    } @else {
      @if (!emAndamento()) {
        <form class="form" (submit)="$event.preventDefault(); pedir()">
          <p class="explicacao">
            O usuário de <strong>{{ dispositivo().hostname }}</strong> verá o seu nome, o motivo e se você vai só ver ou
            também controlar, e precisa clicar em <strong>Sim</strong> em até {{ limites.segundosAceite }} s. Durante o acesso,
            uma barra no alto da tela dele mostra que você está conectado, com um botão para encerrar{{
              controle() ? ' e outro para tirar o seu controle (“Só ver”)' : '' }}.
          </p>
          <input class="entrada" type="text" aria-label="Motivo" data-testid="motivo"
                 placeholder="Motivo (ex.: Chamado #123 — erro ao abrir o sistema)" [maxLength]="limites.motivoMaximo"
                 [value]="motivo()" (input)="motivo.set($any($event.target).value)" />
          @if (escolherSessao()) {
            <label class="campo">
              Sessão do Windows
              <select class="entrada" data-testid="sessao-windows" aria-label="Sessão do Windows"
                      (change)="sessaoEscolhida.set(+$any($event.target).value)">
                @for (s of sessoesWindows(); track s.id) {
                  <option [value]="s.id" [disabled]="s.estado !== 'ATIVA'" [selected]="s.id === sessaoSelecionada()">
                    {{ descreverSessao(s) }}
                  </option>
                }
              </select>
            </label>
          }
          <label class="opcao">
            <input type="checkbox" data-testid="controle" [checked]="controle()"
                   (change)="controle.set($any($event.target).checked)" />
            Ver e controlar (mouse e teclado)
          </label>
          @if (podeNaoAssistido()) {
            <label class="opcao">
              <input type="checkbox" data-testid="nao-assistido" [checked]="naoAssistido()"
                     (change)="naoAssistido.set($any($event.target).checked)" />
              Sem pedir licença (acesso não assistido)
            </label>
            @if (naoAssistido()) {
              <p class="aviso aviso--info" data-testid="aviso-nao-assistido">
                O acesso começa sem a pergunta ao usuário. Se houver alguém na tela, essa pessoa vê a barra com o seu nome
                e pode encerrar. Use quando não houver ninguém para permitir (servidor, computador fora do expediente).
              </p>
            }
          }
          <div class="acoes">
            <button mat-flat-button type="submit" data-testid="pedir" [disabled]="!podePedir()">
              <mat-icon>screen_share</mat-icon> Pedir acesso
            </button>
            @if (!dispositivo().online) {
              <span class="dica">O computador está offline.</span>
            }
          </div>
        </form>
      }

      @if (sessao.etapa() === 'abrindo') {
        <mat-progress-bar mode="indeterminate" />
      }

      @if (sessao.erro(); as erro) {
        <p class="aviso aviso--erro" role="alert" data-testid="erro">{{ erro }}</p>
      }

      @if (atual(); as s) {
        <div class="situacao" data-testid="situacao" role="status">
          <span class="badge" [class]="tom(s)">{{ rotulo(s) }}</span>
          <span>{{ descricao(s) }}</span>
        </div>
      }

      @if (emAndamento()) {
        <div class="tela" [class.tela--esperando]="!sessao.video()">
          <video #video autoplay playsinline muted data-testid="video" aria-label="Tela do computador remoto"
                 [class.controlavel]="sessao.controlando()" [attr.tabindex]="sessao.controlando() ? 0 : null"
                 (pointermove)="mover($event)" (pointerdown)="apertar($event)" (pointerup)="soltar($event)"
                 (pointercancel)="soltarTudo()" (wheel)="rolar($event)" (contextmenu)="menu($event)"
                 (keydown)="tecla($event, true)" (keyup)="tecla($event, false)" (blur)="soltarTudo()"
                 (fullscreenchange)="telaCheiaMudou()"></video>
          @if (!sessao.video()) {
            <span class="tela__espera">
              {{ atual()?.status === 'ATIVA' ? 'Recebendo a imagem…' : 'A imagem aparece aqui quando o usuário permitir.' }}
            </span>
          }
        </div>
        <div class="acoes">
          <button mat-stroked-button type="button" (click)="telaCheia()" [disabled]="!sessao.video()" data-testid="tela-cheia">
            <mat-icon>fullscreen</mat-icon> Tela cheia
          </button>
          @if (sessao.controlando() && dispositivo().acessoNaoAssistidoHabilitado) {
            <button mat-stroked-button type="button" (click)="ctrlAltDel()" data-testid="ctrl-alt-del"
                    title="Tela de segurança do Windows (bloquear, trocar usuário, Gerenciador de Tarefas)">
              <mat-icon>keyboard</mat-icon> Ctrl+Alt+Del
            </button>
          }
          <button mat-flat-button type="button" class="perigo" (click)="encerrar()" data-testid="encerrar">
            <mat-icon>stop_screen_share</mat-icon> Encerrar
          </button>
        </div>
      }

      @if (sessao.controlando()) {
        <p class="dica" data-testid="dica-controle">
          Clique na imagem para usar o teclado do computador. Em tela cheia, atalhos como Alt+Tab e Esc também vão para ele
          (segure Esc para sair da tela cheia).
        </p>
      }

      <h3 class="titulo">Sessões anteriores</h3>
      @if (historico.error()) {
        <p class="aviso aviso--erro">{{ erroHttp(historico.error()) }}</p>
      } @else if (historico.hasValue()) {
        <ul class="lista" data-testid="historico">
          @for (item of historico.value().itens; track item.id) {
            <li>
              <span class="badge" [class]="tom(item)">{{ rotulo(item) }}</span>
              <span class="lista__quando">{{ item.solicitadaEm | date: 'dd/MM/yyyy HH:mm' }}</span>
              <p class="lista__texto">{{ item.motivo }}</p>
              <span class="lista__origem">
                {{ item.usuario.nome }} · {{ modoHistorico(item) }} · {{ item.usuarioLocal ?? 'sem resposta na máquina' }}{{ item.mensagem ? ' · ' + item.mensagem : '' }}
              </span>
            </li>
          } @empty {
            <p class="vazio">Nenhum acesso remoto a este computador.</p>
          }
        </ul>
      }
    }
  `,
  styles: `
    .form { display: grid; gap: 12px; margin-top: 16px; }
    .explicacao { margin: 0; color: var(--jp-text-muted); font-size: 14px; }
    .entrada { font: inherit; padding: 10px 12px; border: 1px solid var(--jp-border); border-radius: 8px; width: 100%; box-sizing: border-box; }
    .acoes { display: flex; gap: 12px; align-items: center; flex-wrap: wrap; margin-top: 12px; }
    .dica { color: var(--jp-text-muted); font-size: 13px; }
    .opcao { display: flex; gap: 8px; align-items: center; font-size: 14px; }
    .campo { display: grid; gap: 4px; font-size: 13px; color: var(--jp-text-muted); }
    .tela video.controlavel { cursor: crosshair; touch-action: none; outline: none; }
    .tela video.controlavel:focus-visible { box-shadow: inset 0 0 0 2px #60a5fa; }
    .situacao { display: flex; gap: 10px; align-items: center; margin-top: 16px; flex-wrap: wrap; }
    .tela { margin-top: 12px; background: #0b1220; border-radius: 8px; overflow: hidden; display: grid; place-items: center; min-height: 240px; }
    .tela video { width: 100%; max-height: 70vh; display: block; }
    .tela--esperando video { display: none; }
    .tela__espera { color: #cbd5e1; font-size: 14px; padding: 24px; text-align: center; }
    .perigo { --mdc-filled-button-container-color: #b91c1c; }
    .titulo { margin: 24px 0 0; font-size: 15px; }
    .lista { list-style: none; margin: 8px 0 0; padding: 0; }
    .lista li { padding: 10px 0; border-bottom: 1px solid var(--jp-border); }
    .lista__quando { margin-left: 8px; color: var(--jp-text-muted); font-size: 13px; }
    .lista__texto { margin: 6px 0 2px; word-break: break-word; }
    .lista__origem { color: var(--jp-text-muted); font-size: 12px; }
    .vazio { color: var(--jp-text-muted); font-size: 13px; }
  `,
})
export class AcessoRemotoDispositivo {
  readonly dispositivo = input.required<Dispositivo>();

  private readonly service = inject(AcessoRemotoService);
  protected readonly sessao = this.service.novaSessao();
  protected readonly limites = LIMITES_SESSAO;
  protected readonly motivo = signal('');
  protected readonly controle = signal(false);
  protected readonly naoAssistido = signal(false);

  /** Sessões do Windows informadas pelo agente (4c). Com uma só (ou nenhuma), o agente escolhe sozinho. */
  protected readonly sessoesWindows = computed(() => this.dispositivo().sessoesWindows ?? []);
  protected readonly escolherSessao = computed(() => this.sessoesWindows().length > 1);
  protected readonly sessaoEscolhida = signal<number | null>(null);

  /** A escolhida, se ainda estiver ativa; senão a tela física com alguém, outra com alguém ou a tela de login. */
  protected readonly sessaoSelecionada = computed(() => {
    const ativas = this.sessoesWindows().filter((s) => s.estado === 'ATIVA');
    const escolhida = ativas.find((s) => s.id === this.sessaoEscolhida());
    return (
      escolhida ??
      ativas.find((s) => s.tipo === 'CONSOLE' && s.usuario !== null) ??
      ativas.find((s) => s.usuario !== null) ??
      ativas[0]
    )?.id ?? null;
  });

  private readonly auth = inject(AuthService);

  /** As duas chaves do ADR-018: a permissão do técnico logado e a trava liberada no computador (a API confere de novo). */
  protected readonly podeNaoAssistido = computed(() => {
    const usuario = this.auth.usuario();
    return (
      !!usuario?.acessoNaoAssistido &&
      (usuario.perfil === 'ADMIN' || usuario.perfil === 'TECNICO') &&
      this.dispositivo().acessoNaoAssistidoHabilitado
    );
  });

  /** Botões do mouse apertados no vídeo (o arraste continua valendo fora da imagem até soltar). */
  private readonly botoesApertados = new Set<number>();
  private movimentoPendente: PontoNormalizado | null = null;
  private quadroAgendado = false;
  private readonly elementoVideo = viewChild<ElementRef<HTMLVideoElement>>('video');

  protected readonly atual = this.sessao.sessao;
  protected readonly emAndamento = computed(() => {
    const s = this.atual();
    return this.sessao.etapa() === 'abrindo' || (s !== null && sessaoEmAndamento(s.status));
  });
  protected readonly podePedir = computed(
    () =>
      this.dispositivo().online &&
      !this.emAndamento() &&
      this.motivo().trim().length >= LIMITES_SESSAO.motivoMinimo &&
      (!this.escolherSessao() || this.sessaoSelecionada() !== null),
  );

  private readonly versaoHistorico = signal(0);
  protected readonly historico = rxResource({
    params: () => ({ id: this.dispositivo().id, versao: this.versaoHistorico() }),
    stream: ({ params }) => this.service.historico(params.id, { tamanhoPagina: 10 }),
  });

  constructor() {
    // O <video> só existe durante a sessão: liga o stream quando os dois estão prontos.
    effect(() => {
      const video = this.elementoVideo()?.nativeElement;
      if (video) {
        // O atributo `muted` criado pelo Angular (setAttribute) não liga a PROPRIEDADE muted: sem ela, o navegador
        // trata o vídeo como "com som" e bloqueia o autoplay — a imagem chega, decodifica e fica parada.
        video.muted = true;
        video.srcObject = this.sessao.video();
        if (video.srcObject) {
          void video.play().catch(() => undefined); // outra troca de stream interrompe o play(): não é erro
        }
      }
    });

    // Sessão terminada: o histórico ganha a linha nova.
    effect(() => {
      if (this.sessao.etapa() === 'terminada') {
        this.versaoHistorico.update((v) => v + 1);
      }
    });

    // Fechar a aba ou o diálogo encerra a sessão (o servidor avisa o agente, que tira a barra da tela).
    inject(DestroyRef).onDestroy(() => void this.sessao.descartar());
  }

  protected pedir(): void {
    if (this.podePedir()) {
      void this.sessao.iniciar(
        this.dispositivo().id,
        this.motivo(),
        this.controle(),
        this.podeNaoAssistido() && this.naoAssistido(),
        this.escolherSessao() ? this.sessaoSelecionada() : null,
      );
    }
  }

  protected descreverSessao(s: SessaoWindows): string {
    const quem = s.usuario ?? 'Tela de login (ninguém conectado)';
    const onde = s.tipo === 'CONSOLE' ? 'tela física' : 'Área de Trabalho Remota';
    return `${quem} — ${onde}, sessão ${s.id}${s.estado === 'ATIVA' ? '' : ' (desconectada — sem tela)'}`;
  }

  protected encerrar(): void {
    void this.sessao.encerrar();
  }

  /** Só aparece com controle e com a trava do não assistido liberada no computador (o agente confere de novo). */
  protected ctrlAltDel(): void {
    this.sessao.enviarEntrada(MENSAGEM_CTRL_ALT_DEL);
  }

  protected telaCheia(): void {
    const video = this.elementoVideo()?.nativeElement;
    void video
      ?.requestFullscreen?.()
      .then(() => {
        if (this.sessao.controlando()) {
          // Em tela cheia o navegador deixa a página receber Alt+Tab, a tecla Windows e Esc (Keyboard Lock).
          video.focus();
          void tecladoDoNavegador()?.lock?.().catch(() => undefined);
        }
      })
      .catch(() => undefined);
  }

  protected telaCheiaMudou(): void {
    if (!document.fullscreenElement) {
      tecladoDoNavegador()?.unlock?.();
    }
  }

  // ---------- Mouse e teclado (só com controle) ----------

  protected mover(e: PointerEvent): void {
    if (!this.sessao.controlando()) {
      return;
    }
    const p = this.ponto(e);
    if (!p || (!p.dentro && this.botoesApertados.size === 0)) {
      return; // nas faixas pretas, sem arrastar: nada a mover
    }
    // Um movimento por quadro de tela (~60/s): o último ponto é o que importa.
    this.movimentoPendente = p;
    if (!this.quadroAgendado) {
      this.quadroAgendado = true;
      agendarQuadro(() => this.enviarMovimentoPendente());
    }
  }

  protected apertar(e: PointerEvent): void {
    if (!this.sessao.controlando()) {
      return;
    }
    const video = e.currentTarget as HTMLVideoElement;
    const p = this.ponto(e);
    video.focus(); // o teclado vai para o computador remoto depois do clique
    const mensagem = p?.dentro ? mensagemBotao(e.button, true, p) : null;
    if (!p || !mensagem) {
      return;
    }
    e.preventDefault();
    this.enviarMovimentoPendente();
    this.botoesApertados.add(e.button);
    video.setPointerCapture?.(e.pointerId); // o soltar chega mesmo fora do vídeo
    this.sessao.enviarEntrada(mensagem);
  }

  protected soltar(e: PointerEvent): void {
    if (!this.botoesApertados.delete(e.button)) {
      return;
    }
    e.preventDefault();
    const p = this.ponto(e);
    const mensagem = p ? mensagemBotao(e.button, false, p) : null;
    this.enviarMovimentoPendente();
    this.sessao.enviarEntrada(mensagem ?? MENSAGEM_SOLTAR_TUDO);
  }

  protected rolar(e: WheelEvent): void {
    if (!this.sessao.controlando()) {
      return;
    }
    e.preventDefault(); // a página não rola: a roda é do computador remoto
    for (const mensagem of mensagensRoda(e.deltaX, e.deltaY, e.deltaMode)) {
      this.sessao.enviarEntrada(mensagem);
    }
  }

  protected menu(e: Event): void {
    if (this.sessao.controlando()) {
      e.preventDefault(); // o botão direito vai para o computador, sem o menu do navegador
    }
  }

  protected tecla(e: KeyboardEvent, apertada: boolean): void {
    if (!this.sessao.controlando()) {
      return;
    }
    // Nada de atalho do navegador nem do diálogo (Esc fecharia a janela): a tecla é do computador remoto.
    e.preventDefault();
    e.stopPropagation();
    const mensagem = mensagemTecla(e.code, apertada);
    if (mensagem) {
      this.sessao.enviarEntrada(mensagem);
    }
  }

  /** O vídeo perdeu o foco (outra janela, outra aba): nada pode ficar apertado do outro lado. */
  protected soltarTudo(): void {
    this.botoesApertados.clear();
    this.movimentoPendente = null;
    this.sessao.enviarEntrada(MENSAGEM_SOLTAR_TUDO);
  }

  private ponto(e: MouseEvent): PontoNormalizado | null {
    const video = e.currentTarget as HTMLVideoElement;
    return pontoNoVideo(e.clientX, e.clientY, video.getBoundingClientRect(), video.videoWidth, video.videoHeight);
  }

  private enviarMovimentoPendente(): void {
    this.quadroAgendado = false;
    const p = this.movimentoPendente;
    this.movimentoPendente = null;
    if (p) {
      this.sessao.enviarEntrada(mensagemMover(p));
    }
  }

  protected modoHistorico(s: SessaoRemota): string {
    const tipo = s.modo === 'NAO_ASSISTIDO' ? 'não assistido, ' : '';
    if (!s.controle) {
      return tipo + 'só ver';
    }
    return tipo + (s.controleRetiradoEm ? 'ver e controlar (controle retirado pelo usuário)' : 'ver e controlar');
  }

  protected rotulo(s: SessaoRemota): string {
    return rotuloStatusSessao(s.status);
  }

  protected tom(s: SessaoRemota): string {
    return tomStatusSessao(s.status);
  }

  protected descricao(s: SessaoRemota): string {
    const usuario = s.usuarioLocal ?? 'o usuário';
    switch (s.status) {
      case 'SOLICITADA':
        return s.modo === 'NAO_ASSISTIDO' ? 'Pedido enviado ao computador (sem pergunta ao usuário)…' : 'Pedido enviado ao computador…';
      case 'AGUARDANDO_ACEITE':
        return `Aguardando ${usuario} permitir na tela do computador (até ${LIMITES_SESSAO.segundosAceite} s).`;
      case 'CONECTANDO':
        return s.modo === 'NAO_ASSISTIDO' ? 'Acesso não assistido: conectando o vídeo…' : `${usuario} permitiu. Conectando o vídeo…`;
      case 'ATIVA':
        if (s.controle && s.controleRetiradoEm) {
          return `${usuario} clicou em "Só ver": você continua vendo a tela, sem mouse e teclado.`;
        }
        if (s.controle) {
          return `Você está controlando a tela (mouse e teclado). ${usuario} vê a barra com o seu nome e pode clicar em "Só ver" ou encerrar a qualquer momento.`;
        }
        return `Você está vendo a tela. ${usuario} vê a barra com o seu nome e pode encerrar a qualquer momento.`;
      default:
        return s.mensagem ?? '';
    }
  }

  protected erroHttp(erro: unknown): string {
    return mensagemErro(erro);
  }
}

/** Keyboard Lock (Chrome/Edge): ainda não está nos tipos do TypeScript. */
interface TecladoDoNavegador {
  lock?(): Promise<void>;
  unlock?(): void;
}

function tecladoDoNavegador(): TecladoDoNavegador | undefined {
  return (navigator as Navigator & { keyboard?: TecladoDoNavegador }).keyboard;
}

function agendarQuadro(acao: () => void): void {
  if (typeof requestAnimationFrame === 'function') {
    requestAnimationFrame(() => acao());
  } else {
    setTimeout(acao, 16);
  }
}
