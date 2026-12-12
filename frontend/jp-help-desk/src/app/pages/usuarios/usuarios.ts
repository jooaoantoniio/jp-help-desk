import { BreakpointObserver } from '@angular/cdk/layout';
import { DatePipe } from '@angular/common';
import { Component, computed, inject, linkedSignal, signal } from '@angular/core';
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
import { PerfilBadge } from '../../components/badges/perfil-badge';
import { PaginadorIntl } from '../../components/paginacao/paginador-intl';
import { PERFIL_LABEL, PerfilUsuario } from '../../models/enums';
import { Usuario } from '../../models/usuario';
import { AuthService } from '../../services/auth.service';
import { mensagemErro } from '../../services/erro-api';
import { UsuarioService } from '../../services/usuario.service';
import { UsuarioDialog, UsuarioDialogDados } from './usuario-dialog';

type Situacao = 'todos' | 'ativos' | 'inativos';
const ATIVO_POR_SITUACAO: Record<Situacao, boolean | undefined> = { todos: undefined, ativos: true, inativos: false };

/** Gerenciamento de usuários (somente ADMIN). */
@Component({
  selector: 'app-usuarios',
  imports: [
    DatePipe, ReactiveFormsModule, MatTableModule, MatPaginatorModule, MatFormFieldModule, MatInputModule,
    MatSelectModule, MatButtonModule, MatIconModule, MatProgressBarModule, MatTooltipModule, PerfilBadge,
  ],
  providers: [{ provide: MatPaginatorIntl, useClass: PaginadorIntl }],
  templateUrl: './usuarios.html',
  styleUrl: './usuarios.scss',
})
export class Usuarios {
  private readonly auth = inject(AuthService);
  private readonly usuarioService = inject(UsuarioService);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly opcoesPerfil = Object.entries(PERFIL_LABEL) as [PerfilUsuario, string][];
  protected readonly meuId = computed(() => this.auth.usuario()?.id);

  protected readonly ehMobile = toSignal(
    inject(BreakpointObserver).observe('(max-width: 959.98px)').pipe(map((estado) => estado.matches)),
    { initialValue: false },
  );
  protected readonly colunas = computed(() =>
    this.ehMobile() ? ['usuario', 'acoes'] : ['usuario', 'perfil', 'situacao', 'criadoEm', 'acoes'],
  );

  // ---------- Filtros e paginação ----------

  protected readonly busca = new FormControl('', { nonNullable: true });
  private readonly termo = toSignal(
    this.busca.valueChanges.pipe(debounceTime(300), map((texto) => texto.trim()), distinctUntilChanged()),
    { initialValue: '' },
  );
  protected readonly perfil = signal<PerfilUsuario | null>(null);
  protected readonly situacao = signal<Situacao>('todos');

  protected readonly pagina = linkedSignal({
    source: () => [this.termo(), this.perfil(), this.situacao()],
    computation: () => 1,
  });
  protected readonly tamanhoPagina = signal(10);

  protected readonly usuarios = rxResource({
    params: () => ({
      busca: this.termo(),
      perfil: this.perfil() ?? undefined,
      ativo: ATIVO_POR_SITUACAO[this.situacao()],
      pagina: this.pagina(),
      tamanhoPagina: this.tamanhoPagina(),
    }),
    stream: ({ params }) => this.usuarioService.listar(params),
  });
  protected readonly mensagemErro = computed(() => mensagemErro(this.usuarios.error()));
  protected readonly filtrando = computed(() => this.termo() !== '' || this.perfil() !== null || this.situacao() !== 'todos');

  protected paginar(evento: PageEvent): void {
    this.tamanhoPagina.set(evento.pageSize);
    this.pagina.set(evento.pageIndex + 1);
  }

  protected limparFiltros(): void {
    this.busca.setValue('');
    this.perfil.set(null);
    this.situacao.set('todos');
  }

  // ---------- Ações ----------

  protected abrirFormulario(usuario: Usuario | null = null): void {
    const dados: UsuarioDialogDados = { usuario, ehVoceMesmo: usuario?.id === this.meuId() };

    this.dialog
      .open(UsuarioDialog, { data: dados, width: '560px', maxWidth: '95vw' })
      .afterClosed()
      .pipe(filter((salvo): salvo is Usuario => salvo !== undefined))
      .subscribe((salvo) => {
        this.usuarios.reload();
        // Editou a própria conta: atualiza o nome exibido no cabeçalho.
        if (salvo.id === this.meuId()) {
          this.auth.recarregarUsuario().subscribe();
        }
        this.snackBar.open(usuario ? `Usuário "${salvo.nome}" atualizado.` : `Usuário "${salvo.nome}" criado.`, 'OK', {
          duration: 3000,
        });
      });
  }

  protected desativar(usuario: Usuario): void {
    const dados: ConfirmacaoDialogDados = {
      titulo: 'Desativar usuário',
      mensagem: `${usuario.nome} não conseguirá mais entrar no sistema (inclusive quem já estiver logado). Os chamados e o histórico dessa pessoa são mantidos e você pode reativá-la depois.`,
      confirmar: 'Desativar',
      destrutiva: true,
    };

    this.dialog
      .open(ConfirmacaoDialog, { data: dados, width: '440px', maxWidth: '95vw' })
      .afterClosed()
      .pipe(
        filter(Boolean),
        switchMap(() => this.usuarioService.desativar(usuario.id)),
      )
      .subscribe(this.aposAlterar(`Usuário "${usuario.nome}" desativado.`));
  }

  protected ativar(usuario: Usuario): void {
    this.usuarioService.ativar(usuario.id).subscribe(this.aposAlterar(`Usuário "${usuario.nome}" reativado.`));
  }

  /** Só ADMIN e TÉCNICO podem receber a permissão de terminal remoto (o backend recusa USUARIO). */
  protected podeTerTerminal(usuario: Usuario): boolean {
    return usuario.perfil !== 'USUARIO';
  }

  /** Revoga direto; conceder pede confirmação, porque libera execução de comandos como SYSTEM. */
  protected alternarTerminal(usuario: Usuario): void {
    if (usuario.terminalRemoto) {
      this.usuarioService
        .alterarTerminalRemoto(usuario.id, false)
        .subscribe(this.aposAlterarTerminal(usuario, `Terminal remoto revogado de "${usuario.nome}".`));
      return;
    }

    const dados: ConfirmacaoDialogDados = {
      titulo: 'Permitir terminal remoto',
      mensagem: `${usuario.nome} poderá executar comandos PowerShell e CMD nos computadores em que o terminal foi liberado na instalação do agente. Os comandos rodam como SYSTEM e ficam registrados na auditoria.`,
      confirmar: 'Permitir',
      destrutiva: true,
    };

    this.dialog
      .open(ConfirmacaoDialog, { data: dados, width: '440px', maxWidth: '95vw' })
      .afterClosed()
      .pipe(
        filter(Boolean),
        switchMap(() => this.usuarioService.alterarTerminalRemoto(usuario.id, true)),
      )
      .subscribe(this.aposAlterarTerminal(usuario, `Terminal remoto permitido para "${usuario.nome}".`));
  }

  /** Revoga direto (e o servidor encerra as sessões não assistidas em andamento); conceder pede confirmação. */
  protected alternarNaoAssistido(usuario: Usuario): void {
    if (usuario.acessoNaoAssistido) {
      this.usuarioService
        .alterarAcessoNaoAssistido(usuario.id, false)
        .subscribe(this.aposAlterarTerminal(usuario, `Acesso não assistido revogado de "${usuario.nome}".`));
      return;
    }

    const dados: ConfirmacaoDialogDados = {
      titulo: 'Permitir acesso não assistido',
      mensagem: `${usuario.nome} poderá ver e controlar, sem pedir licença ao usuário, os computadores em que o acesso não assistido foi liberado na instalação do agente. Quem estiver na tela vê uma barra com o nome do técnico, e tudo fica na auditoria.`,
      confirmar: 'Permitir',
      destrutiva: true,
    };

    this.dialog
      .open(ConfirmacaoDialog, { data: dados, width: '440px', maxWidth: '95vw' })
      .afterClosed()
      .pipe(
        filter(Boolean),
        switchMap(() => this.usuarioService.alterarAcessoNaoAssistido(usuario.id, true)),
      )
      .subscribe(this.aposAlterarTerminal(usuario, `Acesso não assistido permitido para "${usuario.nome}".`));
  }

  /** Revoga direto; conceder pede confirmação, porque libera encerrar processos e parar serviços. */
  protected alternarGerenciamento(usuario: Usuario): void {
    if (usuario.gerenciamentoRemoto) {
      this.usuarioService
        .alterarGerenciamentoRemoto(usuario.id, false)
        .subscribe(this.aposAlterarTerminal(usuario, `Gerenciamento remoto revogado de "${usuario.nome}".`));
      return;
    }

    const dados: ConfirmacaoDialogDados = {
      titulo: 'Permitir gerenciamento remoto',
      mensagem: `${usuario.nome} poderá encerrar processos e iniciar, parar ou reiniciar serviços do Windows nos computadores em que o gerenciamento foi liberado na instalação do agente. Cada ação pede um motivo e fica registrada na auditoria.`,
      confirmar: 'Permitir',
      destrutiva: true,
    };

    this.dialog
      .open(ConfirmacaoDialog, { data: dados, width: '440px', maxWidth: '95vw' })
      .afterClosed()
      .pipe(
        filter(Boolean),
        switchMap(() => this.usuarioService.alterarGerenciamentoRemoto(usuario.id, true)),
      )
      .subscribe(this.aposAlterarTerminal(usuario, `Gerenciamento remoto permitido para "${usuario.nome}".`));
  }

  /** Revoga direto; conceder pede confirmação, porque libera copiar arquivos dos computadores e para eles. */
  protected alternarTransferencia(usuario: Usuario): void {
    if (usuario.transferenciaArquivos) {
      this.usuarioService
        .alterarTransferenciaArquivos(usuario.id, false)
        .subscribe(this.aposAlterarTerminal(usuario, `Transferência de arquivos revogada de "${usuario.nome}".`));
      return;
    }

    const dados: ConfirmacaoDialogDados = {
      titulo: 'Permitir transferência de arquivos',
      mensagem: `${usuario.nome} poderá ver pastas, baixar e enviar arquivos (até 100 MB) nos computadores em que a transferência foi liberada na instalação do agente. Cada cópia pede um motivo e fica registrada na auditoria com o SHA-256.`,
      confirmar: 'Permitir',
      destrutiva: true,
    };

    this.dialog
      .open(ConfirmacaoDialog, { data: dados, width: '440px', maxWidth: '95vw' })
      .afterClosed()
      .pipe(
        filter(Boolean),
        switchMap(() => this.usuarioService.alterarTransferenciaArquivos(usuario.id, true)),
      )
      .subscribe(this.aposAlterarTerminal(usuario, `Transferência de arquivos permitida para "${usuario.nome}".`));
  }

  private aposAlterarTerminal(usuario: Usuario, mensagem: string) {
    const observador = this.aposAlterar(mensagem);
    return {
      ...observador,
      next: () => {
        observador.next();
        // Alterou a própria permissão: as abas Terminal e Acesso remoto dos dispositivos dependem dela.
        if (usuario.id === this.meuId()) {
          this.auth.recarregarUsuario().subscribe();
        }
      },
    };
  }

  private aposAlterar(mensagem: string) {
    return {
      next: () => {
        this.usuarios.reload();
        this.snackBar.open(mensagem, 'OK', { duration: 3000 });
      },
      error: (erro: unknown) => this.snackBar.open(mensagemErro(erro), 'OK', { duration: 6000 }),
    };
  }
}
