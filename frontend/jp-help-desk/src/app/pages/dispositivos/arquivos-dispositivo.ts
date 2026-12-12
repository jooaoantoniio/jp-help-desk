import { DatePipe } from '@angular/common';
import { HttpErrorResponse, HttpEvent, HttpEventType } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Observable } from 'rxjs';
import {
  ArquivoEnviado,
  filtrarItens,
  formatarTamanho,
  ItemPasta,
  juntarCaminho,
  LIMITE_TRANSFERENCIA_BYTES,
  MOTIVO_MAXIMO_TRANSFERENCIA,
  MOTIVO_MINIMO_TRANSFERENCIA,
  partesCaminho,
} from '../../models/arquivos';
import { ProblemDetails } from '../../models/comum';
import { Dispositivo } from '../../models/dispositivo';
import { ArquivosService, SALVAR_ARQUIVO } from '../../services/arquivos.service';
import { AuthService } from '../../services/auth.service';
import { mensagemErro } from '../../services/erro-api';

/** Cópia escolhida, esperando o motivo e a confirmação. */
type Pendente = { tipo: 'baixar'; item: ItemPasta; caminho: string } | { tipo: 'enviar'; arquivo: File; pasta: string };

/**
 * Aba "Arquivos" do detalhe do dispositivo (Remote Management, Fase 5, parte 5b — ADR-020). Navega pelas pastas do
 * computador, baixa e envia arquivos de até 100 MB. Tudo pede a permissão "Transferência de arquivos" e a trava
 * liberada na máquina; cada cópia pede um motivo e vai para a auditoria com o SHA-256.
 */
@Component({
  selector: 'app-arquivos-dispositivo',
  imports: [DatePipe, MatButtonModule, MatIconModule, MatProgressBarModule, MatTooltipModule],
  template: `
    @if (!dispositivo().online || !dispositivo().ativo) {
      <p class="aviso aviso--info" data-testid="offline">O computador precisa estar online para mostrar os arquivos.</p>
    } @else if (!podeTransferir()) {
      <p class="dica" data-testid="sem-permissao">
        Ver pastas e copiar arquivos pede a permissão "Transferência de arquivos" (concedida por um administrador).
      </p>
    } @else if (!dispositivo().transferenciaArquivosHabilitado) {
      <p class="dica" data-testid="transferencia-bloqueada">
        A transferência de arquivos não está liberada neste computador. Quem libera é o administrador da máquina, na instalação
        (TRANSFERENCIA_ARQUIVOS=1) ou com <code>JpHelpDesk.Agent.exe transferencia-arquivos habilitar</code>.
      </p>
    } @else {
      <nav class="trilha" aria-label="Pasta atual" data-testid="trilha">
        @for (parte of trilha(); track parte.caminho; let ultima = $last) {
          @if (ultima) {
            <span class="trilha__atual" aria-current="location">{{ parte.rotulo }}</span>
          } @else {
            <button type="button" class="trilha__parte" (click)="abrir(parte.caminho)" [disabled]="ocupado()">{{ parte.rotulo }}</button>
            <span class="trilha__sep" aria-hidden="true">›</span>
          }
        }
      </nav>

      <div class="barra">
        <form class="ir" (submit)="$event.preventDefault(); irPara()">
          <input class="entrada" type="text" aria-label="Ir para a pasta" data-testid="ir-caminho" placeholder="Ir para (ex.: C:\\Users)"
                 [value]="digitado()" (input)="digitado.set($any($event.target).value)" />
          <button mat-stroked-button type="submit" [disabled]="!digitado().trim() || ocupado()" data-testid="ir">Ir</button>
        </form>
        <input class="entrada busca" type="search" aria-label="Filtrar" data-testid="busca" placeholder="Filtrar nesta pasta"
               [value]="busca()" (input)="busca.set($any($event.target).value)" />
        <button mat-stroked-button type="button" (click)="pasta.reload()" [disabled]="pasta.isLoading()" data-testid="atualizar">
          <mat-icon>refresh</mat-icon> Atualizar
        </button>
        <input #seletor type="file" hidden (change)="escolherArquivo(seletor)" data-testid="seletor" />
        <button mat-flat-button type="button" (click)="seletor.click()" [disabled]="!caminho() || ocupado()" data-testid="enviar"
                [matTooltip]="caminho() ? 'Enviar um arquivo para esta pasta' : 'Abra uma pasta para enviar'">
          <mat-icon>upload</mat-icon> Enviar arquivo
        </button>
      </div>

      @if (pendente(); as p) {
        <form class="confirmacao" data-testid="confirmacao" (submit)="$event.preventDefault(); confirmar()">
          <strong data-testid="confirmacao-titulo">{{ tituloPendente() }}</strong>
          <span class="dica">
            @if (p.tipo === 'enviar') {
              O arquivo é criado em {{ p.pasta }} (nunca substitui um existente). Quem estiver usando o computador pode vê-lo.
            } @else {
              A cópia fica registrada na auditoria com o caminho, o tamanho e o SHA-256.
            }
          </span>
          <input class="entrada" type="text" aria-label="Motivo" data-testid="motivo" placeholder="Motivo (ex.: Chamado #123 — log do erro)"
                 [maxLength]="motivoMaximo" [value]="motivo()" (input)="motivo.set($any($event.target).value)" />
          <div class="confirmacao__acoes">
            <button mat-button type="button" (click)="pendente.set(null)" [disabled]="ocupado()" data-testid="desistir">Cancelar</button>
            <button mat-flat-button type="submit" [disabled]="!podeConfirmar()" data-testid="confirmar">
              {{ p.tipo === 'enviar' ? 'Enviar' : 'Baixar' }}
            </button>
          </div>
          @if (progresso() !== null) {
            <mat-progress-bar mode="determinate" [value]="progresso()" data-testid="progresso" />
            <span class="dica" role="status">{{ progresso() }}%</span>
          } @else if (ocupado()) {
            <mat-progress-bar mode="indeterminate" />
          }
        </form>
      }

      @if (sucesso(); as mensagem) {
        <p class="aviso aviso--sucesso" role="status" data-testid="sucesso">{{ mensagem }}</p>
      }
      @if (erroCopia(); as erro) {
        <p class="aviso aviso--erro" role="alert" data-testid="erro-copia">{{ erro }}</p>
      }

      @if (pasta.isLoading()) {
        <mat-progress-bar mode="indeterminate" />
      }

      @if (pasta.error()) {
        <p class="aviso aviso--erro" role="alert" data-testid="erro-lista">{{ erro(pasta.error()) }}</p>
      } @else if (pasta.hasValue()) {
        @if (pasta.value().itensOmitidos > 0) {
          <p class="dica" data-testid="omitidos">Mostrando os primeiros {{ pasta.value().itens.length }} itens; {{ pasta.value().itensOmitidos }} não couberam.
            Use "Ir para" com uma pasta mais específica.</p>
        }
        <div class="tabela-rolagem">
          <table class="tabela" data-testid="tabela-arquivos">
            <thead>
              <tr><th>Nome</th><th class="num">Tamanho</th><th>Modificado em</th><th></th></tr>
            </thead>
            <tbody>
              @for (item of itensVisiveis(); track item.nome) {
                <tr>
                  <td>
                    @if (item.pasta) {
                      <button type="button" class="link" (click)="abrir(destino(item))" [disabled]="ocupado()" [attr.data-testid]="'abrir-' + item.nome">
                        <mat-icon aria-hidden="true">{{ caminho() ? 'folder' : 'storage' }}</mat-icon> {{ item.nome }}
                      </button>
                    } @else {
                      <span class="arquivo"><mat-icon aria-hidden="true">description</mat-icon> {{ item.nome }}</span>
                    }
                  </td>
                  <td class="num">{{ item.tamanhoBytes === null ? '' : tamanho(item.tamanhoBytes) }}</td>
                  <td>{{ item.modificadoEm ? (item.modificadoEm | date: 'dd/MM/yyyy HH:mm') : '' }}</td>
                  <td class="acoes">
                    @if (!item.pasta) {
                      <button mat-icon-button type="button" (click)="escolherDownload(item)" [disabled]="ocupado()"
                              [attr.data-testid]="'baixar-' + item.nome" matTooltip="Baixar" [attr.aria-label]="'Baixar ' + item.nome">
                        <mat-icon>download</mat-icon>
                      </button>
                    }
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="4" class="vazio">{{ busca() ? 'Nada com esse filtro.' : 'Pasta vazia.' }}</td></tr>
              }
            </tbody>
          </table>
        </div>
      }
    }
  `,
  styles: `
    :host { display: block; padding-top: 12px; }
    .trilha { display: flex; flex-wrap: wrap; align-items: center; gap: 4px; margin-bottom: 8px; font-size: 14px; }
    .trilha__parte, .link { background: none; border: 0; padding: 2px 4px; color: var(--jp-primary); cursor: pointer; font: inherit; border-radius: 4px; }
    .trilha__parte:hover, .link:hover { text-decoration: underline; }
    .trilha__parte:disabled, .link:disabled { color: var(--jp-text-muted); cursor: default; }
    .trilha__atual { font-weight: 600; padding: 2px 4px; }
    .trilha__sep { color: var(--jp-text-muted); }
    .barra { display: flex; flex-wrap: wrap; gap: 8px 12px; align-items: center; }
    .ir { display: flex; gap: 8px; flex: 2 1 280px; }
    .ir .entrada { flex: 1; min-width: 0; }
    .busca { flex: 1 1 160px; min-width: 140px; }
    .entrada { padding: 8px 10px; border: 1px solid var(--jp-border); border-radius: 6px; font: inherit; background: transparent; color: inherit; }
    .dica { color: var(--jp-text-muted); font-size: 13px; margin: 8px 0; }
    .confirmacao { display: flex; flex-direction: column; gap: 8px; margin: 12px 0; padding: 12px; border: 1px solid var(--jp-border); border-radius: 8px; }
    .confirmacao__acoes { display: flex; justify-content: flex-end; gap: 8px; }
    .tabela-rolagem { max-height: 48vh; overflow: auto; margin-top: 8px; }
    .tabela { width: 100%; border-collapse: collapse; font-size: 14px; }
    .tabela th { position: sticky; top: 0; background: var(--jp-surface); text-align: left; font-weight: 600; }
    .tabela th, .tabela td { padding: 4px 8px; border-bottom: 1px solid var(--jp-border); vertical-align: middle; }
    .link, .arquivo { display: inline-flex; align-items: center; gap: 6px; text-align: left; }
    .link mat-icon, .arquivo mat-icon { width: 18px; height: 18px; font-size: 18px; flex: none; }
    .arquivo mat-icon { color: var(--jp-text-muted); }
    .num { text-align: right; white-space: nowrap; }
    .acoes { text-align: right; white-space: nowrap; width: 1%; }
    .vazio { color: var(--jp-text-muted); text-align: center; }
    .aviso--sucesso { background: var(--jp-status-resolvido-bg); color: var(--jp-status-resolvido-fg); margin: 8px 0; word-break: break-all; }
    .aviso--erro { margin: 8px 0; }
  `,
})
export class ArquivosDispositivo {
  readonly dispositivo = input.required<Dispositivo>();

  private readonly arquivos = inject(ArquivosService);
  private readonly auth = inject(AuthService);
  private readonly salvar = inject(SALVAR_ARQUIVO);

  /** Pasta aberta ('' = unidades). */
  protected readonly caminho = signal('');
  protected readonly digitado = signal('');
  protected readonly busca = signal('');

  protected readonly pendente = signal<Pendente | null>(null);
  protected readonly motivo = signal('');
  protected readonly ocupado = signal(false);
  protected readonly progresso = signal<number | null>(null);
  protected readonly sucesso = signal<string | null>(null);
  protected readonly erroCopia = signal<string | null>(null);

  protected readonly motivoMaximo = MOTIVO_MAXIMO_TRANSFERENCIA;

  /** A permissão pode ter mudado depois do login: a aba confere com a API ao abrir (que decide de qualquer forma). */
  protected readonly podeTransferir = computed(() => {
    const usuario = this.auth.usuario();
    return !!usuario?.transferenciaArquivos && (usuario.perfil === 'ADMIN' || usuario.perfil === 'TECNICO');
  });

  private readonly liberado = computed(() => {
    const d = this.dispositivo();
    return d.online && d.ativo && d.transferenciaArquivosHabilitado && this.podeTransferir() ? d.id : undefined;
  });

  protected readonly pasta = rxResource({
    params: () => {
      const id = this.liberado();
      return id ? { id, caminho: this.caminho() } : undefined;
    },
    stream: ({ params }) => this.arquivos.listar(params.id, params.caminho),
  });

  protected readonly trilha = computed(() => partesCaminho(this.caminho()));

  protected readonly itensVisiveis = computed(() => (this.pasta.hasValue() ? filtrarItens(this.pasta.value().itens, this.busca()) : []));

  protected readonly tituloPendente = computed(() => {
    const p = this.pendente();
    if (!p) {
      return '';
    }
    return p.tipo === 'baixar'
      ? `Baixar "${p.item.nome}" (${formatarTamanho(p.item.tamanhoBytes ?? 0)})?`
      : `Enviar "${p.arquivo.name}" (${formatarTamanho(p.arquivo.size)}) para esta pasta?`;
  });

  protected readonly podeConfirmar = computed(
    () => !!this.pendente() && !this.ocupado() && this.motivo().trim().length >= MOTIVO_MINIMO_TRANSFERENCIA,
  );

  constructor() {
    this.auth.recarregarUsuario().pipe(takeUntilDestroyed()).subscribe({ error: () => undefined });
  }

  protected abrir(caminho: string): void {
    this.caminho.set(caminho);
    this.busca.set('');
    this.pendente.set(null);
    this.limparMensagens();
  }

  protected irPara(): void {
    const caminho = this.digitado().trim();
    if (caminho) {
      this.abrir(caminho);
      this.digitado.set('');
    }
  }

  /** Pasta ou unidade da lista: na raiz o nome já é o caminho ("C:\"). */
  protected destino(item: ItemPasta): string {
    return this.caminho() ? juntarCaminho(this.pasta.value()?.caminho || this.caminho(), item.nome) : item.nome;
  }

  protected escolherDownload(item: ItemPasta): void {
    this.escolher({ tipo: 'baixar', item, caminho: this.destino(item) });
  }

  protected escolherArquivo(seletor: HTMLInputElement): void {
    const arquivo = seletor.files?.[0];
    seletor.value = ''; // escolher o mesmo arquivo de novo também dispara "change"
    if (!arquivo) {
      return;
    }

    if (arquivo.size > LIMITE_TRANSFERENCIA_BYTES) {
      this.pendente.set(null);
      this.limparMensagens();
      this.erroCopia.set(`"${arquivo.name}" tem ${formatarTamanho(arquivo.size)}; o limite é 100 MB.`);
      return;
    }

    this.escolher({ tipo: 'enviar', arquivo, pasta: this.pasta.value()?.caminho || this.caminho() });
  }

  protected confirmar(): void {
    const p = this.pendente();
    if (!p || !this.podeConfirmar()) {
      return;
    }

    const id = this.dispositivo().id;
    const motivo = this.motivo().trim();
    this.ocupado.set(true);
    this.progresso.set(null);
    this.limparMensagens();

    if (p.tipo === 'baixar') {
      this.acompanhar(this.arquivos.baixar(id, p.caminho, motivo), (conteudo) => {
        this.salvar(conteudo, p.item.nome);
        this.sucesso.set(`Baixado: ${p.item.nome} (${formatarTamanho(conteudo.size)}).`);
      });
    } else {
      this.acompanhar(this.arquivos.enviar(id, p.pasta, p.arquivo, motivo), (enviado: ArquivoEnviado) => {
        this.sucesso.set(`Enviado: ${enviado.caminho} (${formatarTamanho(enviado.tamanhoBytes)}) · SHA-256 ${enviado.sha256}`);
        this.pasta.reload();
      });
    }
  }

  protected tamanho(bytes: number): string {
    return formatarTamanho(bytes);
  }

  protected erro(erro: unknown): string {
    return mensagemErro(erro);
  }

  /** Progresso pelos eventos do HttpClient; no fim, o corpo vai para quem chamou. */
  private acompanhar<T>(eventos: Observable<HttpEvent<T>>, concluir: (corpo: T) => void): void {
    eventos.subscribe({
      next: (evento) => {
        if (evento.type === HttpEventType.UploadProgress || evento.type === HttpEventType.DownloadProgress) {
          if (evento.total) {
            this.progresso.set(Math.round((100 * evento.loaded) / evento.total));
          }
        } else if (evento.type === HttpEventType.Response) {
          this.ocupado.set(false);
          this.progresso.set(null);
          this.pendente.set(null);
          concluir(evento.body as T);
        }
      },
      error: async (erro: unknown) => {
        this.ocupado.set(false);
        this.progresso.set(null);
        this.erroCopia.set(await mensagemErroDeCopia(erro));
      },
    });
  }

  private escolher(pendente: Pendente): void {
    this.pendente.set(pendente);
    this.motivo.set('');
    this.limparMensagens();
  }

  private limparMensagens(): void {
    this.sucesso.set(null);
    this.erroCopia.set(null);
  }
}

/**
 * No download a resposta é pedida como Blob, então o ProblemDetails de um erro também chega como Blob: lê o texto
 * para mostrar o motivo de verdade (ex.: "Esta pasta é protegida"). Conexão interrompida no meio = status 0.
 */
async function mensagemErroDeCopia(erro: unknown): Promise<string> {
  if (erro instanceof HttpErrorResponse && erro.error instanceof Blob) {
    try {
      const problema = JSON.parse(await erro.error.text()) as ProblemDetails;
      return mensagemErro(new HttpErrorResponse({ error: problema, status: erro.status, statusText: erro.statusText }));
    } catch {
      // corpo que não é JSON: segue para a mensagem padrão
    }
  }

  if (erro instanceof HttpErrorResponse && erro.status === 0) {
    return 'A cópia foi interrompida (o computador desconectou ou o arquivo não conferiu). Nada foi salvo; tente de novo.';
  }

  return mensagemErro(erro);
}
