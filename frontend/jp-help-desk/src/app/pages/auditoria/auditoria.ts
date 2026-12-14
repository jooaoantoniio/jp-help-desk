import { BreakpointObserver } from '@angular/cdk/layout';
import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, signal } from '@angular/core';
import { rxResource, toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatPaginatorIntl, MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectModule } from '@angular/material/select';
import { MatTableModule } from '@angular/material/table';
import { ActivatedRoute, Router } from '@angular/router';
import { map } from 'rxjs';
import { PaginadorIntl } from '../../components/paginacao/paginador-intl';
import { EventoAuditoria, MAXIMO_EXPORTACAO, nomeComputador } from '../../models/auditoria';
import { ProblemDetails } from '../../models/comum';
import { SALVAR_ARQUIVO } from '../../services/arquivos.service';
import { AuditoriaService, nomeDoArquivo } from '../../services/auditoria.service';
import { mensagemErro } from '../../services/erro-api';
import {
  contarFiltrosAuditoria,
  filtroAuditoriaParaApi,
  filtroAuditoriaParaUrl,
  FiltroAuditoriaTela,
  lerFiltroAuditoria,
} from './filtro-auditoria';

/**
 * Trilha de auditoria do Remote Management (Fase 5e): quem fez o quê, em qual computador e quando. Somente ADMIN.
 * Os filtros ficam na URL; "Exportar CSV" baixa o resultado filtrado e também fica registrado na auditoria.
 */
@Component({
  selector: 'app-auditoria',
  imports: [
    DatePipe, ReactiveFormsModule, MatTableModule, MatPaginatorModule, MatFormFieldModule, MatInputModule,
    MatSelectModule, MatButtonModule, MatIconModule, MatProgressBarModule,
  ],
  providers: [{ provide: MatPaginatorIntl, useClass: PaginadorIntl }],
  templateUrl: './auditoria.html',
  styleUrl: './auditoria.scss',
})
export class Auditoria {
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly auditoriaService = inject(AuditoriaService);
  private readonly salvar = inject(SALVAR_ARQUIVO);

  protected readonly ehMobile = toSignal(
    inject(BreakpointObserver).observe('(max-width: 959.98px)').pipe(map((estado) => estado.matches)),
    { initialValue: false },
  );

  // ---------- Estado: a URL é a fonte da verdade ----------

  private readonly queryParams = toSignal(this.route.queryParamMap, { requireSync: true });
  protected readonly filtro = computed(() => lerFiltroAuditoria(this.queryParams()));
  protected readonly totalFiltros = computed(() => contarFiltrosAuditoria(this.filtro()));

  protected readonly eventos = rxResource({
    params: () => filtroAuditoriaParaApi(this.filtro()),
    stream: ({ params }) => this.auditoriaService.listar(params),
  });

  protected readonly opcoes = rxResource({ stream: () => this.auditoriaService.opcoes() });

  /** Total do filtro atual (para o aviso do limite da exportação). */
  protected readonly total = computed(() => (this.eventos.hasValue() ? this.eventos.value().totalItens : 0));
  protected readonly maximoExportacao = MAXIMO_EXPORTACAO;

  // ---------- Opções dos filtros ----------

  protected readonly grupos = computed(() => (this.opcoes.hasValue() ? this.opcoes.value().grupos : []));
  protected readonly usuarios = computed(() => (this.opcoes.hasValue() ? this.opcoes.value().usuarios : []));
  protected readonly dispositivos = computed(() => (this.opcoes.hasValue() ? this.opcoes.value().dispositivos : []));

  /** Ações do grupo escolhido no formulário (todas quando não há grupo). */
  protected readonly grupoEscolhido = signal<string | null>(null);
  protected readonly acoes = computed(() => {
    const acoes = this.opcoes.hasValue() ? this.opcoes.value().acoes : [];
    const grupo = this.grupoEscolhido();
    return grupo ? acoes.filter((a) => a.grupo === grupo) : acoes;
  });

  // ---------- Formulário ----------

  protected readonly form = inject(NonNullableFormBuilder).group({
    texto: [''],
    dispositivoId: [null as string | null],
    usuario: [null as number | 'sem' | null],
    grupo: [null as string | null],
    acao: [null as string | null],
    de: [''],
    ate: [''],
  });

  protected readonly colunas = ['ocorridoEm', 'acao', 'usuario', 'computador', 'detalhes', 'ip'];

  protected readonly exportando = signal(false);
  protected readonly mensagemExportacao = signal<string | null>(null);
  protected readonly erroExportacao = signal<string | null>(null);

  constructor() {
    // Formulário acompanha a URL (link vindo de um computador, botão Voltar...).
    effect(() => {
      const f = this.filtro();
      this.form.reset({ texto: f.texto, dispositivoId: f.dispositivoId, usuario: f.usuario, grupo: f.grupo, acao: f.acao, de: f.de, ate: f.ate },
        { emitEvent: false });
      this.grupoEscolhido.set(f.grupo);
    });

    // Trocar o grupo limpa uma ação que não pertence a ele.
    this.form.controls.grupo.valueChanges.subscribe((grupo) => {
      this.grupoEscolhido.set(grupo);
      const acao = this.form.controls.acao.value;
      if (acao && grupo && !this.acoes().some((a) => a.codigo === acao)) {
        this.form.controls.acao.setValue(null);
      }
    });
  }

  protected filtrar(): void {
    this.navegar({ ...this.form.getRawValue(), pagina: 1, tamanhoPagina: this.filtro().tamanhoPagina });
  }

  protected limpar(): void {
    this.navegar({ tamanhoPagina: this.filtro().tamanhoPagina });
  }

  protected paginar(evento: PageEvent): void {
    this.navegar({ ...this.filtro(), pagina: evento.pageIndex + 1, tamanhoPagina: evento.pageSize });
  }

  protected exportar(): void {
    this.exportando.set(true);
    this.mensagemExportacao.set(null);
    this.erroExportacao.set(null);
    const fuso = Intl.DateTimeFormat().resolvedOptions().timeZone;

    this.auditoriaService.exportar(filtroAuditoriaParaApi(this.filtro()), fuso).subscribe({
      next: (resposta) => {
        this.exportando.set(false);
        this.salvar(resposta.body!, nomeDoArquivo(resposta.headers.get('Content-Disposition')));
        const total = Number(resposta.headers.get('X-Total-Eventos') ?? 0);
        this.mensagemExportacao.set(
          total > MAXIMO_EXPORTACAO
            ? `Exportados os ${formatarInteiro(MAXIMO_EXPORTACAO)} eventos mais recentes de ${formatarInteiro(total)}. Para o restante, filtre um período menor.`
            : `Exportados ${formatarInteiro(total)} evento(s). A exportação ficou registrada na auditoria.`,
        );
        this.eventos.reload(); // a própria exportação entrou na trilha
      },
      error: async (erro: unknown) => {
        this.exportando.set(false);
        this.erroExportacao.set(await mensagemErroDeBlob(erro));
      },
    });
  }

  protected computador(evento: EventoAuditoria): string {
    return nomeComputador(evento);
  }

  /** Nome do computador nas opções do filtro. */
  protected rotuloDispositivo(d: { id: string; hostname: string | null; ativo: boolean }): string {
    const nome = d.hostname ?? `${d.id.slice(0, 8)}… (apagado)`;
    return d.hostname && !d.ativo ? `${nome} (revogado)` : nome;
  }

  protected erro(erro: unknown): string {
    return mensagemErro(erro);
  }

  private navegar(filtro: Partial<FiltroAuditoriaTela>): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams: filtroAuditoriaParaUrl(filtro) });
  }
}

/** Número com separador de milhar pt-BR (os testes rodam sem o locale carregado). */
export function formatarInteiro(n: number): string {
  return String(Math.trunc(n)).replace(/\B(?=(\d{3})+(?!\d))/g, '.');
}

/** Pedida como Blob, a resposta de erro também chega como Blob: lê o ProblemDetails para mostrar o motivo. */
async function mensagemErroDeBlob(erro: unknown): Promise<string> {
  if (erro instanceof HttpErrorResponse && erro.error instanceof Blob) {
    try {
      const problema = JSON.parse(await erro.error.text()) as ProblemDetails;
      return mensagemErro(new HttpErrorResponse({ error: problema, status: erro.status, statusText: erro.statusText }));
    } catch {
      // corpo que não é JSON: mensagem padrão
    }
  }
  return mensagemErro(erro);
}
