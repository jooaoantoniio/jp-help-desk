import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, DestroyRef, inject, input, signal } from '@angular/core';
import { rxResource, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { filter, interval, switchMap, take, timeout } from 'rxjs';
import { Dispositivo } from '../../models/dispositivo';
import { filtrarSoftwares, formatarBytes, percentualUso, USO_DISCO_ALERTA, Volume } from '../../models/inventario';
import { DispositivoService } from '../../services/dispositivo.service';
import { mensagemErro } from '../../services/erro-api';

/** Quantos programas a tabela mostra de uma vez (o filtro encontra o resto). */
export const MAXIMO_PROGRAMAS_EXIBIDOS = 300;

/** Depois de pedir a coleta, quanto tempo esperar o inventário novo chegar. */
const ESPERA_INVENTARIO_MS = 30_000;
const INTERVALO_CONSULTA_MS = 2_000;

type SituacaoPedido = 'ocioso' | 'enviando' | 'aguardando' | 'sem-resposta';

/** Aba "Inventário" do detalhe do dispositivo: hardware, usuários, discos, rede e programas instalados. */
@Component({
  selector: 'app-inventario-dispositivo',
  imports: [DatePipe, DecimalPipe, MatButtonModule, MatIconModule, MatProgressBarModule],
  template: `
    <div class="topo">
      <p class="topo__quando" data-testid="coletado-em">
        @if (inventario.value(); as inv) {
          Coletado em {{ inv.coletadoEm | date: 'dd/MM/yyyy HH:mm' }}
        }
      </p>
      @if (dispositivo().ativo) {
        <button mat-stroked-button type="button" data-testid="atualizar-inventario"
                [disabled]="!dispositivo().online || situacao() === 'enviando' || situacao() === 'aguardando'"
                (click)="atualizar()">
          <mat-icon>refresh</mat-icon> Atualizar agora
        </button>
      }
    </div>
    @if (dispositivo().ativo && !dispositivo().online) {
      <p class="dica">A coleta sob demanda fica disponível com o computador online.</p>
    }
    @switch (situacao()) {
      @case ('aguardando') {
        <p class="aviso" role="status" data-testid="aguardando">Pedido enviado. Aguardando o agente coletar…</p>
      }
      @case ('sem-resposta') {
        <p class="aviso aviso--erro" role="alert">O agente não enviou o inventário em 30 segundos. Veja a aba "Logs do agente".</p>
      }
    }
    @if (erroPedido(); as erro) {
      <p class="aviso aviso--erro" role="alert">{{ erro }}</p>
    }

    @if (inventario.isLoading() || situacao() === 'aguardando') {
      <mat-progress-bar mode="indeterminate" />
    }

    @if (inventario.error()) {
      <p class="aviso aviso--erro" role="alert">{{ erro(inventario.error()) }}</p>
    } @else if (inventario.hasValue()) {
      @if (inventario.value(); as inv) {
        <h3>Hardware</h3>
        <dl class="dados">
          <dt>Fabricante</dt>
          <dd>{{ inv.hardware.fabricante ?? 'Não informado' }}</dd>
          <dt>Modelo</dt>
          <dd>{{ inv.hardware.modelo ?? 'Não informado' }}</dd>
          <dt>Número de série</dt>
          <dd class="mono">{{ inv.hardware.numeroSerie ?? 'Não informado' }}</dd>
          <dt>Processador</dt>
          <dd>
            {{ inv.hardware.processador ?? 'Não informado' }}
            @if (inv.hardware.nucleosFisicos) {
              <span class="sec">({{ inv.hardware.nucleosFisicos }} núcleos, {{ inv.hardware.processadoresLogicos }} threads)</span>
            }
          </dd>
          <dt>Memória</dt>
          <dd>{{ bytes(inv.hardware.memoriaTotalBytes) }}</dd>
        </dl>

        <h3>Usuários conectados</h3>
        @for (s of inv.usuarios; track s.usuario + s.tipoSessao) {
          <p class="linha">
            <mat-icon class="linha__icone">{{ s.tipoSessao === 'Remota' ? 'cast' : 'person' }}</mat-icon>
            {{ s.usuario }}
            <span class="sec">· {{ rotuloSessao(s.tipoSessao) }}{{ s.ativa ? '' : ' · desconectada' }}</span>
          </p>
        } @empty {
          <p class="vazio">Nenhum usuário com sessão aberta.</p>
        }

        <h3>Armazenamento</h3>
        @for (v of inv.volumes; track v.letra) {
          <div class="volume" data-testid="volume">
            <div class="volume__titulo">
              <strong>{{ v.letra }}</strong>
              <span class="sec">{{ v.rotulo ?? '' }} {{ v.sistemaArquivos ?? '' }}</span>
              <span class="volume__livre">{{ bytes(v.livreBytes) }} livres de {{ bytes(v.tamanhoBytes) }}</span>
            </div>
            <mat-progress-bar mode="determinate" [value]="uso(v)" [class.alerta]="uso(v) >= alerta"
                              [attr.aria-label]="v.letra + ' ' + uso(v) + '% usado'" />
          </div>
        } @empty {
          <p class="vazio">Nenhum volume informado.</p>
        }
        @for (d of inv.discos; track $index) {
          <p class="linha">
            <mat-icon class="linha__icone">storage</mat-icon>
            {{ d.modelo }}
            <span class="sec">· {{ bytes(d.tamanhoBytes) }}{{ d.tipoMidia ? ' · ' + d.tipoMidia : '' }}{{ d.barramento ? ' · ' + d.barramento : '' }}</span>
          </p>
        }

        <h3>Rede</h3>
        @for (r of inv.redes; track r.nome) {
          <div class="rede">
            <strong>{{ r.nome }}</strong> <span class="sec">{{ r.descricao }}</span>
            <dl class="dados dados--compacto">
              <dt>IPv4</dt>
              <dd class="mono">{{ r.ipv4.join(', ') || '–' }}</dd>
              @if (r.ipv6.length) {
                <dt>IPv6</dt>
                <dd class="mono quebra">{{ r.ipv6.join(', ') }}</dd>
              }
              <dt>MAC</dt>
              <dd class="mono">{{ r.mac ?? '–' }}</dd>
              <dt>Gateway</dt>
              <dd class="mono">{{ r.gateways.join(', ') || '–' }}</dd>
              @if (r.velocidadeMbps) {
                <dt>Velocidade</dt>
                <dd>{{ r.velocidadeMbps | number }} Mbps</dd>
              }
            </dl>
          </div>
        } @empty {
          <p class="vazio">Nenhuma placa de rede conectada.</p>
        }

        <h3>Programas instalados <span class="sec">({{ inv.softwares.length }})</span></h3>
        <input class="busca" type="search" placeholder="Filtrar por nome ou fabricante" aria-label="Filtrar programas"
               [value]="filtro()" (input)="filtro.set($any($event.target).value)" />
        <div class="tabela-rolagem">
          <table class="tabela">
            <thead>
              <tr><th>Nome</th><th>Versão</th><th>Fabricante</th><th>Instalado em</th></tr>
            </thead>
            <tbody>
              @for (s of programasExibidos(); track $index) {
                <tr data-testid="programa">
                  <td>
                    {{ s.nome }}
                    @if (s.escopo !== 'Máquina' || s.arquitetura === '32 bits') {
                      <span class="sec">· {{ s.escopo !== 'Máquina' ? 'só do usuário' : '32 bits' }}</span>
                    }
                  </td>
                  <td>{{ s.versao ?? '–' }}</td>
                  <td>{{ s.fabricante ?? '–' }}</td>
                  <td>{{ s.instaladoEm ? (s.instaladoEm | date: 'dd/MM/yyyy') : '–' }}</td>
                </tr>
              } @empty {
                <tr><td colspan="4" class="vazio">Nenhum programa encontrado.</td></tr>
              }
            </tbody>
          </table>
        </div>
        @if (programasFiltrados().length > maximoExibidos) {
          <p class="vazio">Mostrando {{ maximoExibidos }} de {{ programasFiltrados().length }}. Use o filtro para encontrar os demais.</p>
        }
      } @else {
        <p class="vazio" data-testid="sem-inventario">
          Este computador ainda não enviou inventário. O agente envia automaticamente ao se conectar.
        </p>
      }
    }
  `,
  styles: `
    :host { display: block; padding-top: 12px; }
    .topo { display: flex; align-items: center; justify-content: space-between; gap: 12px; flex-wrap: wrap; }
    .topo__quando { margin: 0; color: var(--jp-text-muted); font-size: 13px; }
    .dica { color: var(--jp-text-muted); font-size: 12px; margin: 4px 0 0; text-align: right; }
    h3 { font-size: 15px; font-weight: 600; margin: 20px 0 8px; }
    .dados { display: grid; grid-template-columns: max-content 1fr; gap: 6px 16px; margin: 0; }
    .dados--compacto { margin: 4px 0 0 8px; font-size: 13px; }
    dt { color: var(--jp-text-muted); }
    dd { margin: 0; }
    .sec { color: var(--jp-text-muted); font-size: 13px; }
    .mono { font-family: ui-monospace, Consolas, monospace; font-size: 13px; }
    .quebra { word-break: break-all; }
    .linha { display: flex; align-items: center; gap: 6px; margin: 4px 0; flex-wrap: wrap; }
    .linha__icone { font-size: 18px; width: 18px; height: 18px; color: var(--jp-text-muted); }
    .volume { margin: 8px 0 12px; }
    .volume__titulo { display: flex; gap: 8px; align-items: baseline; flex-wrap: wrap; margin-bottom: 4px; }
    .volume__livre { margin-left: auto; font-size: 13px; }
    .alerta { --mat-progress-bar-active-indicator-color: #b91c1c; }
    .rede { margin: 8px 0 12px; }
    .rede > .sec { margin-left: 6px; }
    .busca { width: 100%; box-sizing: border-box; padding: 8px 10px; border: 1px solid var(--jp-border); border-radius: 6px; font: inherit; margin-bottom: 8px; }
    .tabela-rolagem { max-height: 360px; overflow: auto; border: 1px solid var(--jp-border); border-radius: 6px; }
    .tabela { width: 100%; border-collapse: collapse; font-size: 13px; }
    .tabela th { position: sticky; top: 0; background: var(--jp-content-bg); text-align: left; padding: 6px 8px; font-weight: 600; }
    .tabela td { padding: 6px 8px; border-top: 1px solid var(--jp-border); vertical-align: top; }
    .vazio { color: var(--jp-text-muted); font-size: 13px; }
    @media (max-width: 599.98px) {
      .dados { grid-template-columns: 1fr; gap: 2px; }
      dd { margin-bottom: 6px; }
      .tabela th:nth-child(3), .tabela td:nth-child(3) { display: none; }
    }
  `,
})
export class InventarioDispositivo {
  readonly dispositivo = input.required<Dispositivo>();

  private readonly dispositivoService = inject(DispositivoService);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly alerta = USO_DISCO_ALERTA;
  protected readonly maximoExibidos = MAXIMO_PROGRAMAS_EXIBIDOS;

  protected readonly inventario = rxResource({
    params: () => this.dispositivo().id,
    stream: ({ params }) => this.dispositivoService.inventario(params),
  });

  protected readonly filtro = signal('');
  protected readonly situacao = signal<SituacaoPedido>('ocioso');
  protected readonly erroPedido = signal<string | null>(null);

  protected readonly programasFiltrados = computed(() =>
    filtrarSoftwares(this.inventario.value()?.softwares ?? [], this.filtro()),
  );
  protected readonly programasExibidos = computed(() => this.programasFiltrados().slice(0, MAXIMO_PROGRAMAS_EXIBIDOS));

  protected atualizar(): void {
    const id = this.dispositivo().id;
    const anterior = this.inventario.value()?.recebidoEm ?? null;
    this.situacao.set('enviando');
    this.erroPedido.set(null);

    this.dispositivoService
      .solicitarInventario(id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => this.aguardarNovo(id, anterior),
        error: (erro: unknown) => {
          this.situacao.set('ocioso');
          this.erroPedido.set(mensagemErro(erro));
        },
      });
  }

  /** A API só confirma o pedido; o inventário chega alguns segundos depois. */
  private aguardarNovo(id: string, anterior: string | null): void {
    this.situacao.set('aguardando');
    interval(INTERVALO_CONSULTA_MS)
      .pipe(
        switchMap(() => this.dispositivoService.inventario(id)),
        filter((inv) => inv !== null && inv.recebidoEm !== anterior),
        take(1),
        timeout(ESPERA_INVENTARIO_MS),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (inv) => {
          this.inventario.set(inv);
          this.situacao.set('ocioso');
        },
        error: () => this.situacao.set('sem-resposta'),
      });
  }

  protected bytes(valor: number | null): string {
    return formatarBytes(valor);
  }

  protected uso(volume: Volume): number {
    return percentualUso(volume);
  }

  protected rotuloSessao(tipo: string): string {
    return tipo === 'Remota' ? 'Área de Trabalho Remota' : tipo === 'Console' ? 'no computador' : 'sessão';
  }

  protected erro(erro: unknown): string {
    return mensagemErro(erro);
  }
}
