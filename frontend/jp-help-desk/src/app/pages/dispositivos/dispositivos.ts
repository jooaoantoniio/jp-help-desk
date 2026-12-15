import { BreakpointObserver } from '@angular/cdk/layout';
import { DatePipe, NgTemplateOutlet } from '@angular/common';
import { Component, computed, DestroyRef, inject, linkedSignal, signal } from '@angular/core';
import { rxResource, toSignal } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorIntl, MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTableModule } from '@angular/material/table';
import { MatTooltipModule } from '@angular/material/tooltip';
import { debounceTime, distinctUntilChanged, filter, map, switchMap } from 'rxjs';
import { ConfirmacaoDialog, ConfirmacaoDialogDados } from '../../components/dialogs/confirmacao-dialog';
import { PaginadorIntl } from '../../components/paginacao/paginador-intl';
import { Dispositivo, tempoRelativo } from '../../models/dispositivo';
import { AuthService } from '../../services/auth.service';
import { DispositivoService } from '../../services/dispositivo.service';
import { mensagemErro } from '../../services/erro-api';
import { AbaDispositivo, DispositivoDetalheDialog, DispositivoDetalheDados } from './dispositivo-detalhe-dialog';
import { TokensRegistroDialog } from './tokens-registro-dialog';

type FiltroStatus = 'todos' | 'online' | 'offline';
type FiltroSituacao = 'em-uso' | 'revogados' | 'todos';

const ONLINE_POR_STATUS: Record<FiltroStatus, boolean | undefined> = { todos: undefined, online: true, offline: false };
const ATIVO_POR_SITUACAO: Record<FiltroSituacao, boolean | undefined> = { 'em-uso': true, revogados: false, todos: undefined };

/** Intervalo de atualização automática do status online/offline. */
export const INTERVALO_ATUALIZACAO_MS = 15_000;

/**
 * Remote Management: computadores com o Windows Agent, status online/offline em tempo quase real.
 * ADMIN e TECNICO veem; somente ADMIN gerencia tokens de instalação e revoga computadores.
 */
@Component({
  selector: 'app-dispositivos',
  imports: [
    DatePipe, NgTemplateOutlet, ReactiveFormsModule, MatTableModule, MatPaginatorModule, MatFormFieldModule, MatInputModule,
    MatSelectModule, MatButtonModule, MatIconModule, MatProgressBarModule, MatTooltipModule,
  ],
  providers: [{ provide: MatPaginatorIntl, useClass: PaginadorIntl }],
  templateUrl: './dispositivos.html',
  styleUrl: './dispositivos.scss',
})
export class Dispositivos {
  private readonly auth = inject(AuthService);
  private readonly dispositivoService = inject(DispositivoService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly ehAdmin = computed(() => this.auth.temPerfil('ADMIN'));

  protected readonly ehMobile = toSignal(
    inject(BreakpointObserver).observe('(max-width: 959.98px)').pipe(map((estado) => estado.matches)),
    { initialValue: false },
  );
  protected readonly colunas = computed(() =>
    this.ehMobile() ? ['dispositivo', 'acoes'] : ['dispositivo', 'status', 'sistema', 'agente', 'acoes'],
  );

  /** Relógio da tela: atualiza os "há X min" junto com a consulta periódica. */
  protected readonly agora = signal(new Date());

  // ---------- Filtros e paginação ----------

  protected readonly busca = new FormControl('', { nonNullable: true });
  private readonly termo = toSignal(
    this.busca.valueChanges.pipe(debounceTime(300), map((texto) => texto.trim()), distinctUntilChanged()),
    { initialValue: '' },
  );
  protected readonly status = signal<FiltroStatus>('todos');
  protected readonly situacao = signal<FiltroSituacao>('em-uso');

  protected readonly pagina = linkedSignal({
    source: () => [this.termo(), this.status(), this.situacao()],
    computation: () => 1,
  });
  protected readonly tamanhoPagina = signal(20);

  protected readonly dispositivos = rxResource({
    params: () => ({
      busca: this.termo(),
      online: ONLINE_POR_STATUS[this.status()],
      ativo: ATIVO_POR_SITUACAO[this.situacao()],
      pagina: this.pagina(),
      tamanhoPagina: this.tamanhoPagina(),
    }),
    stream: ({ params }) => this.dispositivoService.listar(params),
  });
  protected readonly resumo = rxResource({ stream: () => this.dispositivoService.resumo() });

  protected readonly mensagemErro = computed(() => mensagemErro(this.dispositivos.error()));
  protected readonly filtrando = computed(
    () => this.termo() !== '' || this.status() !== 'todos' || this.situacao() !== 'em-uso',
  );

  constructor() {
    // Atualização periódica enquanto a página está aberta e visível (aba em segundo plano não consulta).
    const timer = setInterval(() => this.atualizar(), INTERVALO_ATUALIZACAO_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  protected atualizar(): void {
    if (document.hidden) {
      return;
    }
    this.agora.set(new Date());
    this.dispositivos.reload();
    this.resumo.reload();
  }

  protected ultimoContato(dispositivo: Dispositivo): string {
    return tempoRelativo(dispositivo.ultimoContatoEm, this.agora());
  }

  protected paginar(evento: PageEvent): void {
    this.tamanhoPagina.set(evento.pageSize);
    this.pagina.set(evento.pageIndex + 1);
  }

  protected limparFiltros(): void {
    this.busca.setValue('');
    this.status.set('todos');
    this.situacao.set('em-uso');
  }

  // ---------- Ações ----------

  protected abrirDetalhes(dispositivo: Dispositivo, aba?: AbaDispositivo): void {
    const dados: DispositivoDetalheDados = { dispositivo, ehAdmin: this.ehAdmin(), aba };
    this.dialog.open(DispositivoDetalheDialog, { data: dados, width: '760px', maxWidth: '95vw' });
  }

  /** Atalho da linha: abre os detalhes já na aba "Acesso remoto". */
  protected abrirAcessoRemoto(dispositivo: Dispositivo): void {
    this.abrirDetalhes(dispositivo, 'acesso-remoto');
  }

  protected abrirTokens(): void {
    this.dialog
      .open(TokensRegistroDialog, { width: '760px', maxWidth: '95vw' })
      .afterClosed()
      .subscribe(() => this.atualizar());
  }

  protected revogar(dispositivo: Dispositivo): void {
    const dados: ConfirmacaoDialogDados = {
      titulo: 'Revogar computador',
      mensagem:
        `${dispositivo.hostname} será desconectado agora e o agente não conseguirá mais se autenticar. ` +
        'Para gerenciá-lo de novo será preciso reinstalar o agente com um novo token. A ação fica registrada na auditoria.',
      confirmar: 'Revogar',
      destrutiva: true,
    };

    this.dialog
      .open(ConfirmacaoDialog, { data: dados, width: '460px', maxWidth: '95vw' })
      .afterClosed()
      .pipe(
        filter(Boolean),
        switchMap(() => this.dispositivoService.revogar(dispositivo.id)),
      )
      .subscribe({
        next: () => {
          this.atualizar();
          this.snackBar.open(`"${dispositivo.hostname}" revogado.`, 'OK', { duration: 3000 });
        },
        error: (erro: unknown) => this.snackBar.open(mensagemErro(erro), 'OK', { duration: 6000 }),
      });
  }
}
