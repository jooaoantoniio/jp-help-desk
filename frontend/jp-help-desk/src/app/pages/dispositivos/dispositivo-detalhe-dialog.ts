import { DatePipe } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTabsModule } from '@angular/material/tabs';
import { RouterLink } from '@angular/router';
import { Dispositivo } from '../../models/dispositivo';
import { AuditoriaService } from '../../services/auditoria.service';
import { DispositivoService } from '../../services/dispositivo.service';
import { mensagemErro } from '../../services/erro-api';
import { AcessoRemotoDispositivo } from './acesso-remoto-dispositivo';
import { AlertasDispositivo } from './alertas-dispositivo';
import { ArquivosDispositivo } from './arquivos-dispositivo';
import { GerenciamentoDispositivo } from './gerenciamento-dispositivo';
import { InventarioDispositivo } from './inventario-dispositivo';
import { MonitoramentoDispositivo } from './monitoramento-dispositivo';
import { TerminalDispositivo } from './terminal-dispositivo';

export interface DispositivoDetalheDados {
  dispositivo: Dispositivo;
  /** A aba de auditoria só existe para ADMIN (a API também restringe). */
  ehAdmin: boolean;
  /** Aba aberta ao entrar; sem valor, abre em "Informações". */
  aba?: AbaDispositivo;
}

export type AbaDispositivo = 'informacoes' | 'acesso-remoto';

/** Posição de cada aba no grupo (a ordem do template). */
export const INDICE_ABA: Record<AbaDispositivo, number> = { informacoes: 0, 'acesso-remoto': 5 };

/** Dados completos do computador, inventário, avisos/erros enviados pelo agente e trilha de auditoria. */
@Component({
  selector: 'app-dispositivo-detalhe-dialog',
  imports: [
    DatePipe,
    RouterLink,
    MatDialogModule,
    MatButtonModule,
    MatIconModule,
    MatProgressBarModule,
    MatTabsModule,
    InventarioDispositivo,
    MonitoramentoDispositivo,
    AlertasDispositivo,
    TerminalDispositivo,
    AcessoRemotoDispositivo,
    GerenciamentoDispositivo,
    ArquivosDispositivo,
  ],
  template: `
    <h2 mat-dialog-title>{{ d.hostname }}</h2>
    <mat-dialog-content>
      <mat-tab-group animationDuration="0ms" [selectedIndex]="abaInicial">
        <mat-tab label="Informações">
          <dl class="dados">
            <dt>Status</dt>
            <dd>{{ !d.ativo ? 'Revogado em ' + (d.revogadoEm | date: 'dd/MM/yyyy HH:mm') : d.online ? 'Online' : 'Offline' }}</dd>
            <dt>Último contato</dt>
            <dd>{{ (d.ultimoContatoEm | date: 'dd/MM/yyyy HH:mm:ss') ?? 'Nunca' }}</dd>
            <dt>Último IP</dt>
            <dd>{{ d.ultimoIp ?? '–' }}</dd>
            <dt>Domínio</dt>
            <dd>{{ d.dominio ?? 'Grupo de trabalho' }}</dd>
            <dt>Sistema operacional</dt>
            <dd>{{ d.sistemaOperacional }}</dd>
            <dt>Versão</dt>
            <dd>{{ d.versaoSistema }} ({{ d.arquitetura }})</dd>
            <dt>Tipo de instalação</dt>
            <dd>{{ tipoInstalacao() }}</dd>
            <dt>Versão do agente</dt>
            <dd>{{ d.versaoAgente }}</dd>
            <dt>Terminal remoto</dt>
            <dd>{{ d.terminalRemotoHabilitado ? 'Liberado neste computador' : 'Bloqueado neste computador' }}</dd>
            <dt>Acesso não assistido</dt>
            <dd data-testid="nao-assistido-dispositivo">{{ d.acessoNaoAssistidoHabilitado ? 'Liberado neste computador' : 'Bloqueado neste computador' }}</dd>
            <dt>Processos e serviços</dt>
            <dd data-testid="gerenciamento-dispositivo">{{ d.gerenciamentoRemotoHabilitado ? 'Ações liberadas neste computador' : 'Só leitura (ações bloqueadas neste computador)' }}</dd>
            <dt>Transferência de arquivos</dt>
            <dd data-testid="transferencia-dispositivo">{{ d.transferenciaArquivosHabilitado ? 'Liberada neste computador' : 'Bloqueada neste computador' }}</dd>
            <dt>Registrado em</dt>
            <dd>{{ d.registradoEm | date: 'dd/MM/yyyy HH:mm' }}</dd>
            <dt>Identificador</dt>
            <dd class="mono">{{ d.id }}</dd>
            <dt>Impressão digital da chave</dt>
            <dd class="mono quebra" title="SHA-256 da chave pública do agente">{{ d.impressaoDigitalChave }}</dd>
          </dl>
        </mat-tab>

        <mat-tab label="Inventário">
          <app-inventario-dispositivo [dispositivo]="d" />
        </mat-tab>

        <mat-tab label="Monitoramento">
          <!-- Só ao abrir a aba: o gráfico relê a cada minuto enquanto está na tela. -->
          <ng-template matTabContent>
            <app-monitoramento-dispositivo [dispositivo]="d" />
          </ng-template>
        </mat-tab>

        <mat-tab label="Alertas">
          <ng-template matTabContent>
            <app-alertas-dispositivo [dispositivo]="d" />
          </ng-template>
        </mat-tab>

        <mat-tab label="Terminal">
          <!-- Conteúdo só ao abrir a aba: não consulta permissão/histórico de quem nem olhou o terminal. -->
          <ng-template matTabContent>
            <app-terminal-dispositivo [dispositivo]="d" />
          </ng-template>
        </mat-tab>

        <mat-tab label="Acesso remoto">
          <!-- Só ao abrir a aba: o cliente SignalR é baixado e o hub conectado apenas por quem vai usar. -->
          <ng-template matTabContent>
            <app-acesso-remoto-dispositivo [dispositivo]="d" />
          </ng-template>
        </mat-tab>

        <mat-tab label="Processos e serviços">
          <!-- Só ao abrir a aba: a lista é lida do computador na hora. -->
          <ng-template matTabContent>
            <app-gerenciamento-dispositivo [dispositivo]="d" />
          </ng-template>
        </mat-tab>

        <mat-tab label="Arquivos">
          <!-- Só ao abrir a aba: cada pasta é lida do computador na hora. -->
          <ng-template matTabContent>
            <app-arquivos-dispositivo [dispositivo]="d" />
          </ng-template>
        </mat-tab>

        <mat-tab label="Logs do agente">
          @if (logs.isLoading()) {
            <mat-progress-bar mode="indeterminate" />
          }
          @if (logs.error()) {
            <p class="aviso aviso--erro" role="alert">{{ erro(logs.error()) }}</p>
          } @else if (logs.hasValue()) {
            @if (logs.value().itens.length === 0) {
              <p class="vazio">Nenhum aviso ou erro enviado por este agente.</p>
            } @else {
              <ul class="lista">
                @for (log of logs.value().itens; track log.id) {
                  <li>
                    <span class="badge" [class]="log.nivel === 'WARNING' ? 'prioridade-media' : 'prioridade-critica'">{{ log.nivel }}</span>
                    <span class="lista__quando">{{ log.ocorridoEm | date: 'dd/MM/yyyy HH:mm:ss' }}</span>
                    <p class="lista__texto">{{ log.mensagem }}</p>
                    <span class="lista__origem">{{ log.origem }}</span>
                  </li>
                }
              </ul>
              <p class="vazio">Mostrando os {{ logs.value().itens.length }} mais recentes de {{ logs.value().totalItens }}.
                O log completo fica no computador (%ProgramData%\\JpHelpDesk\\Agent\\logs).</p>
            }
          }
        </mat-tab>

        @if (dados.ehAdmin) {
          <mat-tab label="Auditoria">
            @if (auditoria.isLoading()) {
              <mat-progress-bar mode="indeterminate" />
            }
            @if (auditoria.error()) {
              <p class="aviso aviso--erro" role="alert">{{ erro(auditoria.error()) }}</p>
            } @else if (auditoria.hasValue()) {
              <p class="auditoria-topo">
                Os 50 eventos mais recentes deste computador.
                <a [routerLink]="['/auditoria']" [queryParams]="{ dispositivoId: d.id }" mat-dialog-close data-testid="abrir-auditoria">
                  Ver todos na tela Auditoria, com filtros e exportação
                </a>
              </p>
              <ul class="lista">
                @for (evento of auditoria.value().itens; track evento.id) {
                  <li>
                    <strong>{{ evento.acaoDescricao }}</strong>
                    <span class="lista__quando">{{ evento.ocorridoEm | date: 'dd/MM/yyyy HH:mm:ss' }}</span>
                    <p class="lista__texto">{{ evento.detalhes }}</p>
                    <span class="lista__origem">{{ evento.usuario?.nome ?? 'Agente' }} · IP {{ evento.ip ?? '–' }}</span>
                  </li>
                } @empty {
                  <p class="vazio">Nenhum evento registrado.</p>
                }
              </ul>
            }
          </mat-tab>
        }
      </mat-tab-group>
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-button type="button" mat-dialog-close>Fechar</button>
    </mat-dialog-actions>
  `,
  styles: `
    .dados { display: grid; grid-template-columns: max-content 1fr; gap: 8px 16px; margin: 16px 0 0; }
    dt { color: var(--jp-text-muted); }
    dd { margin: 0; }
    .mono { font-family: ui-monospace, Consolas, monospace; font-size: 13px; }
    .quebra { word-break: break-all; }
    .lista { list-style: none; margin: 12px 0 0; padding: 0; }
    .lista li { padding: 10px 0; border-bottom: 1px solid var(--jp-border); }
    .lista__quando { margin-left: 8px; color: var(--jp-text-muted); font-size: 13px; }
    .lista__texto { margin: 6px 0 2px; white-space: pre-wrap; word-break: break-word; }
    .lista__origem { color: var(--jp-text-muted); font-size: 12px; }
    .auditoria-topo { margin: 12px 0 0; color: var(--jp-text-muted); font-size: 13px; }
    .auditoria-topo a { color: var(--jp-primary); font-weight: 500; }
    .vazio { color: var(--jp-text-muted); font-size: 13px; margin-top: 16px; }
    @media (max-width: 599.98px) { .dados { grid-template-columns: 1fr; gap: 2px; } dd { margin-bottom: 8px; } }
  `,
})
export class DispositivoDetalheDialog {
  protected readonly dados = inject<DispositivoDetalheDados>(MAT_DIALOG_DATA);
  protected readonly d = this.dados.dispositivo;
  protected readonly abaInicial = INDICE_ABA[this.dados.aba ?? 'informacoes'];
  private readonly dispositivoService = inject(DispositivoService);
  private readonly auditoriaService = inject(AuditoriaService);

  protected readonly tipoInstalacao = computed(() => {
    switch (this.d.tipoInstalacao) {
      case 'Client':
        return 'Estação de trabalho';
      case 'Server':
        return 'Servidor (Desktop Experience)';
      case 'Server Core':
        return 'Servidor (Server Core, sem interface gráfica)';
      default:
        return this.d.tipoInstalacao;
    }
  });

  protected readonly logs = rxResource({
    stream: () => this.dispositivoService.logs(this.d.id, { tamanhoPagina: 50 }),
  });

  protected readonly auditoria = rxResource({
    // Sem parâmetros (undefined) o recurso não consulta: TECNICO não chama um endpoint que daria 403.
    params: () => (this.dados.ehAdmin ? this.d.id : undefined),
    stream: ({ params }) => this.auditoriaService.listar({ dispositivoId: params, tamanhoPagina: 50 }),
  });

  protected erro(erro: unknown): string {
    return mensagemErro(erro);
  }
}
