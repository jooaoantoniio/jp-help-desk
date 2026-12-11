import { DatePipe } from '@angular/common';
import { Component, computed, DestroyRef, effect, ElementRef, inject, input, signal, viewChild } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Dispositivo } from '../../models/dispositivo';
import {
  LIMITES_SESSAO,
  rotuloStatusSessao,
  SessaoRemota,
  sessaoEmAndamento,
  tomStatusSessao,
} from '../../models/sessao-remota';
import { AcessoRemotoService } from '../../services/acesso-remoto.service';
import { mensagemErro } from '../../services/erro-api';

/**
 * Aba "Acesso remoto" do detalhe do dispositivo (Remote Management, Fase 4): pede para ver a tela do computador.
 * O usuário da máquina precisa permitir; enquanto a sessão dura, ele vê uma barra com o nome do técnico e um botão
 * "Encerrar". Sem acesso oculto.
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
            O usuário de <strong>{{ dispositivo().hostname }}</strong> verá o seu nome e o motivo, e precisa clicar em
            <strong>Sim</strong> em até {{ limites.segundosAceite }} s. Durante o acesso, uma barra no alto da tela dele mostra
            que você está conectado, com um botão para encerrar.
          </p>
          <input class="entrada" type="text" aria-label="Motivo" data-testid="motivo"
                 placeholder="Motivo (ex.: Chamado #123 — erro ao abrir o sistema)" [maxLength]="limites.motivoMaximo"
                 [value]="motivo()" (input)="motivo.set($any($event.target).value)" />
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
          <video #video autoplay playsinline muted data-testid="video" aria-label="Tela do computador remoto"></video>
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
          <button mat-flat-button type="button" class="perigo" (click)="encerrar()" data-testid="encerrar">
            <mat-icon>stop_screen_share</mat-icon> Encerrar
          </button>
        </div>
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
                {{ item.usuario.nome }} · {{ item.usuarioLocal ?? 'sem resposta na máquina' }}{{ item.mensagem ? ' · ' + item.mensagem : '' }}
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
  private readonly elementoVideo = viewChild<ElementRef<HTMLVideoElement>>('video');

  protected readonly atual = this.sessao.sessao;
  protected readonly emAndamento = computed(() => {
    const s = this.atual();
    return this.sessao.etapa() === 'abrindo' || (s !== null && sessaoEmAndamento(s.status));
  });
  protected readonly podePedir = computed(
    () => this.dispositivo().online && !this.emAndamento() && this.motivo().trim().length >= LIMITES_SESSAO.motivoMinimo,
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
      void this.sessao.iniciar(this.dispositivo().id, this.motivo());
    }
  }

  protected encerrar(): void {
    void this.sessao.encerrar();
  }

  protected telaCheia(): void {
    void this.elementoVideo()?.nativeElement.requestFullscreen?.();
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
        return 'Pedido enviado ao computador…';
      case 'AGUARDANDO_ACEITE':
        return `Aguardando ${usuario} permitir na tela do computador (até ${LIMITES_SESSAO.segundosAceite} s).`;
      case 'CONECTANDO':
        return `${usuario} permitiu. Conectando o vídeo…`;
      case 'ATIVA':
        return `Você está vendo a tela. ${usuario} vê a barra com o seu nome e pode encerrar a qualquer momento.`;
      default:
        return s.mensagem ?? '';
    }
  }

  protected erroHttp(erro: unknown): string {
    return mensagemErro(erro);
  }
}
