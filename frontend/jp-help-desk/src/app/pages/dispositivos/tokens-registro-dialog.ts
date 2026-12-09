import { Clipboard } from '@angular/cdk/clipboard';
import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { filter, finalize, switchMap } from 'rxjs';
import { ConfirmacaoDialog, ConfirmacaoDialogDados } from '../../components/dialogs/confirmacao-dialog';
import { comandoInstalacao, situacaoToken, TokenRegistro, TokenRegistroCriado } from '../../models/dispositivo';
import { DispositivoService } from '../../services/dispositivo.service';
import { aplicarErrosDaApi, mensagemErro } from '../../services/erro-api';

/** Mesmos limites do TokenRegistroRequest da API. */
export const LIMITES_TOKEN = { descricaoMin: 3, descricaoMax: 100, validadeMax: 720, usosMax: 1000 } as const;

const ROTULO_SITUACAO: Record<ReturnType<typeof situacaoToken>, { texto: string; classe: string }> = {
  valido: { texto: 'Válido', classe: 'situacao-ativo' },
  esgotado: { texto: 'Esgotado', classe: 'situacao-inativo' },
  expirado: { texto: 'Expirado', classe: 'situacao-inativo' },
  revogado: { texto: 'Revogado', classe: 'status-cancelado' },
};

/**
 * Tokens de instalação do agente (somente ADMIN). O valor do token é mostrado uma única vez,
 * logo após a criação — a API guarda apenas o hash.
 */
@Component({
  selector: 'app-tokens-registro-dialog',
  imports: [
    DatePipe, ReactiveFormsModule, MatDialogModule, MatButtonModule, MatFormFieldModule, MatInputModule,
    MatIconModule, MatProgressBarModule, MatTooltipModule,
  ],
  template: `
    <h2 mat-dialog-title>Tokens de instalação</h2>
    <mat-dialog-content>
      @if (criado(); as novo) {
        <section class="novo" aria-live="assertive">
          <div class="aviso aviso--info">
            <mat-icon aria-hidden="true">warning</mat-icon>
            <span>Copie o token agora: ele <strong>não será exibido novamente</strong>. Trate-o como uma senha.</span>
          </div>
          <div class="novo__linha">
            <code class="novo__token" data-testid="token-criado">{{ novo.token }}</code>
            <button mat-stroked-button type="button" (click)="copiar(novo.token, 'Token copiado.')">
              <mat-icon>content_copy</mat-icon> Copiar
            </button>
          </div>
          <p class="dica">
            No instalador <code>JpHelpDeskAgentSetup.exe</code>, informe o endereço <code>{{ servidor }}</code> e este token.
            Ele vale até {{ novo.dados.expiraEm | date: 'dd/MM/yyyy HH:mm' }} para
            {{ novo.dados.usosMaximos }} {{ novo.dados.usosMaximos === 1 ? 'computador' : 'computadores' }}.
          </p>
          @let comando = comandoInstalacao(servidor, novo.token);
          <span class="dica">Instalação silenciosa (prompt como administrador; implantação em massa, Server Core):</span>
          <div class="novo__linha">
            <code class="novo__token" data-testid="comando-instalacao">{{ comando }}</code>
            <button mat-stroked-button type="button" (click)="copiar(comando, 'Comando copiado.')">
              <mat-icon>content_copy</mat-icon> Copiar
            </button>
          </div>
          <button mat-button type="button" (click)="criado.set(null)">Criar outro token</button>
        </section>
      } @else {
        <form [formGroup]="form" (ngSubmit)="criar()" novalidate class="form">
          @if (salvando()) {
            <mat-progress-bar mode="indeterminate" class="progresso" />
          }
          @if (erro(); as mensagem) {
            <div class="aviso aviso--erro" role="alert">
              <mat-icon aria-hidden="true">error</mat-icon>
              <span>{{ mensagem }}</span>
            </div>
          }
          <mat-form-field appearance="outline" class="form__descricao">
            <mat-label>Descrição</mat-label>
            <input matInput formControlName="descricao" [maxlength]="limites.descricaoMax"
              placeholder="Ex.: Notebooks do financeiro" />
            @if (form.controls.descricao.hasError('required')) {
              <mat-error>Informe para que serve o token.</mat-error>
            } @else if (form.controls.descricao.hasError('minlength')) {
              <mat-error>Use pelo menos {{ limites.descricaoMin }} caracteres.</mat-error>
            } @else if (form.controls.descricao.hasError('api')) {
              <mat-error>{{ form.controls.descricao.getError('api') }}</mat-error>
            }
          </mat-form-field>
          <mat-form-field appearance="outline">
            <mat-label>Validade (horas)</mat-label>
            <input matInput type="number" formControlName="validadeHoras" min="1" [max]="limites.validadeMax" />
            <mat-hint>1 a {{ limites.validadeMax }} (30 dias)</mat-hint>
            @if (form.controls.validadeHoras.invalid) {
              <mat-error>Entre 1 e {{ limites.validadeMax }} horas.</mat-error>
            }
          </mat-form-field>
          <mat-form-field appearance="outline">
            <mat-label>Computadores</mat-label>
            <input matInput type="number" formControlName="usosMaximos" min="1" [max]="limites.usosMax" />
            <mat-hint>Quantos podem usar este token</mat-hint>
            @if (form.controls.usosMaximos.invalid) {
              <mat-error>Entre 1 e {{ limites.usosMax }}.</mat-error>
            }
          </mat-form-field>
          <button mat-flat-button type="submit" [disabled]="salvando()" class="form__botao">
            <mat-icon>add</mat-icon> Criar token
          </button>
        </form>
      }

      <h3 class="titulo-lista">Tokens recentes</h3>
      @if (tokens.isLoading()) {
        <mat-progress-bar mode="indeterminate" />
      }
      @if (tokens.error()) {
        <p class="aviso aviso--erro" role="alert">{{ mensagem(tokens.error()) }}</p>
      } @else if (tokens.hasValue()) {
        <ul class="lista">
          @for (token of tokens.value(); track token.id) {
            @let situacao = rotulo(token);
            <li>
              <div>
                <strong>{{ token.descricao }}</strong>
                <span class="badge" [class]="situacao.classe">{{ situacao.texto }}</span>
                <span class="lista__detalhe">
                  <code>{{ token.prefixo }}…</code> · {{ token.usos }}/{{ token.usosMaximos }} usos ·
                  expira {{ token.expiraEm | date: 'dd/MM/yyyy HH:mm' }} · por {{ token.criadoPor.nome }}
                </span>
              </div>
              @if (token.valido) {
                <button mat-icon-button type="button" (click)="revogar(token)" matTooltip="Revogar token"
                  [attr.aria-label]="'Revogar token ' + token.descricao">
                  <mat-icon>block</mat-icon>
                </button>
              }
            </li>
          } @empty {
            <p class="dica">Nenhum token criado ainda.</p>
          }
        </ul>
      }
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button type="button" mat-dialog-close>Fechar</button>
    </mat-dialog-actions>
  `,
  styles: `
    .form { position: relative; display: grid; grid-template-columns: 2fr 1fr 1fr; gap: 8px 12px; padding-top: 8px; }
    .form .aviso, .form__descricao, .form__botao { grid-column: 1 / -1; }
    .form__botao { justify-self: end; }
    .progresso { position: absolute; inset: 0 0 auto; }
    .novo { display: flex; flex-direction: column; gap: 12px; padding-top: 8px; }
    .novo__linha { display: flex; flex-wrap: wrap; align-items: center; gap: 12px; }
    .novo__token { flex: 1 1 320px; padding: 10px 12px; border: 1px dashed var(--jp-border); border-radius: 8px;
      font-family: ui-monospace, Consolas, monospace; word-break: break-all; user-select: all; }
    .dica { margin: 0; color: var(--jp-text-muted); font-size: 13px; }
    .titulo-lista { margin: 24px 0 8px; font: var(--mat-sys-title-small); }
    .lista { list-style: none; margin: 0; padding: 0; }
    .lista li { display: flex; align-items: center; justify-content: space-between; gap: 8px; padding: 10px 0;
      border-bottom: 1px solid var(--jp-border); }
    .lista strong { margin-right: 8px; }
    .lista__detalhe { display: block; margin-top: 4px; color: var(--jp-text-muted); font-size: 13px; }
    @media (max-width: 599.98px) { .form { grid-template-columns: 1fr; } }
  `,
})
export class TokensRegistroDialog {
  private readonly dispositivoService = inject(DispositivoService);
  private readonly dialog = inject(MatDialog);
  private readonly dialogRef = inject(MatDialogRef<TokensRegistroDialog>);
  private readonly snackBar = inject(MatSnackBar);
  private readonly clipboard = inject(Clipboard);

  protected readonly limites = LIMITES_TOKEN;
  /** Endereço a informar no instalador (o mesmo pelo qual o HelpDesk está sendo acessado). */
  protected readonly servidor = window.location.origin;
  protected readonly salvando = signal(false);
  protected readonly erro = signal<string | null>(null);
  protected readonly criado = signal<TokenRegistroCriado | null>(null);

  protected readonly tokens = rxResource({ stream: () => this.dispositivoService.listarTokens() });

  protected readonly form = inject(NonNullableFormBuilder).group({
    descricao: ['', [Validators.required, Validators.minLength(LIMITES_TOKEN.descricaoMin), Validators.maxLength(LIMITES_TOKEN.descricaoMax)]],
    validadeHoras: [24, [Validators.required, Validators.min(1), Validators.max(LIMITES_TOKEN.validadeMax)]],
    usosMaximos: [1, [Validators.required, Validators.min(1), Validators.max(LIMITES_TOKEN.usosMax)]],
  });

  protected criar(): void {
    this.form.controls.descricao.setValue(this.form.controls.descricao.value.trim());
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.erro.set(null);
    this.salvando.set(true);
    this.dialogRef.disableClose = true;

    this.dispositivoService
      .criarToken(this.form.getRawValue())
      .pipe(
        finalize(() => {
          this.salvando.set(false);
          this.dialogRef.disableClose = false;
        }),
      )
      .subscribe({
        next: (criado) => {
          this.criado.set(criado);
          this.form.reset();
          this.tokens.reload();
        },
        error: (erro: unknown) => {
          aplicarErrosDaApi(this.form, erro);
          this.erro.set(mensagemErro(erro));
        },
      });
  }

  protected readonly comandoInstalacao = comandoInstalacao;

  protected copiar(texto: string, sucesso: string): void {
    const ok = this.clipboard.copy(texto);
    this.snackBar.open(ok ? sucesso : 'Não foi possível copiar. Selecione o texto e copie manualmente.', 'OK', {
      duration: 3000,
    });
  }

  protected revogar(token: TokenRegistro): void {
    const dados: ConfirmacaoDialogDados = {
      titulo: 'Revogar token',
      mensagem: `O token "${token.descricao}" deixará de registrar computadores. Os computadores já registrados com ele continuam funcionando.`,
      confirmar: 'Revogar',
      destrutiva: true,
    };

    this.dialog
      .open(ConfirmacaoDialog, { data: dados, width: '440px', maxWidth: '95vw' })
      .afterClosed()
      .pipe(
        filter(Boolean),
        switchMap(() => this.dispositivoService.revogarToken(token.id)),
      )
      .subscribe({
        next: () => {
          this.tokens.reload();
          this.snackBar.open(`Token "${token.descricao}" revogado.`, 'OK', { duration: 3000 });
        },
        error: (erro: unknown) => this.snackBar.open(mensagemErro(erro), 'OK', { duration: 6000 }),
      });
  }

  protected rotulo(token: TokenRegistro) {
    return ROTULO_SITUACAO[situacaoToken(token)];
  }

  protected mensagem(erro: unknown): string {
    return mensagemErro(erro);
  }
}
