import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ResultadoPaginado } from '../../models/comum';
import { Dispositivo } from '../../models/dispositivo';
import { SessaoRemota } from '../../models/sessao-remota';
import { CRIAR_HUB_ACESSO_REMOTO, CRIAR_PEER } from '../../services/acesso-remoto.service';
import { HubFalso, PeerFalso, sessaoRemota } from '../../testing/acesso-remoto';
import { AcessoRemotoDispositivo } from './acesso-remoto-dispositivo';

describe('AcessoRemotoDispositivo', () => {
  const historicoUrl = '/api/dispositivos/d1/sessoes-remotas';

  const dispositivo: Dispositivo = {
    id: 'd1',
    hostname: 'PC-FINANCEIRO',
    dominio: null,
    sistemaOperacional: 'Microsoft Windows 11 Pro',
    versaoSistema: '10.0.26100.1',
    tipoInstalacao: 'Client',
    arquitetura: 'X64',
    versaoAgente: '1.0.0',
    online: true,
    ultimoContatoEm: '2026-12-11T12:00:00Z',
    ultimoIp: '10.0.0.5',
    registradoEm: '2026-12-01T12:00:00Z',
    ativo: true,
    revogadoEm: null,
    impressaoDigitalChave: 'AB'.repeat(32),
    terminalRemotoHabilitado: false,
  };

  let hub: HubFalso;
  let peers: PeerFalso[];
  let http: HttpTestingController;

  function pagina(itens: SessaoRemota[]): ResultadoPaginado<SessaoRemota> {
    return { itens, pagina: 1, tamanhoPagina: 10, totalItens: itens.length, totalPaginas: 1 };
  }

  function criar(d: Dispositivo = dispositivo) {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: CRIAR_HUB_ACESSO_REMOTO, useValue: async () => hub },
        { provide: CRIAR_PEER, useValue: (c: RTCConfiguration) => { const p = new PeerFalso(c); peers.push(p); return p as unknown as RTCPeerConnection; } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(AcessoRemotoDispositivo);
    fixture.componentRef.setInput('dispositivo', d);
    TestBed.tick();
    return fixture;
  }

  const el = (fixture: { nativeElement: HTMLElement }, teste: string) =>
    fixture.nativeElement.querySelector<HTMLElement>(`[data-testid="${teste}"]`);

  function digitarMotivo(fixture: { nativeElement: HTMLElement }, texto: string) {
    const campo = el(fixture, 'motivo') as HTMLInputElement;
    campo.value = texto;
    campo.dispatchEvent(new Event('input'));
    TestBed.tick();
  }

  beforeEach(() => {
    hub = new HubFalso();
    peers = [];
  });

  it('só libera o pedido com motivo de 5+ caracteres e computador online', async () => {
    const fixture = criar();
    http.expectOne((r) => r.url === historicoUrl).flush(pagina([]));
    await fixture.whenStable();

    expect((el(fixture, 'pedir') as HTMLButtonElement).disabled).toBe(true);
    digitarMotivo(fixture, 'Cham');
    expect((el(fixture, 'pedir') as HTMLButtonElement).disabled).toBe(true);
    digitarMotivo(fixture, 'Chamado #9');
    expect((el(fixture, 'pedir') as HTMLButtonElement).disabled).toBe(false);
    expect(fixture.nativeElement.textContent).toContain('Nenhum acesso remoto a este computador.');
  });

  it('computador offline não permite pedir', () => {
    const fixture = criar({ ...dispositivo, online: false });
    http.expectOne((r) => r.url === historicoUrl).flush(pagina([]));
    digitarMotivo(fixture, 'Chamado #9');

    expect((el(fixture, 'pedir') as HTMLButtonElement).disabled).toBe(true);
    expect(fixture.nativeElement.textContent).toContain('offline');
  });

  it('acompanha a sessão: aguardando o usuário, ativa e encerrar', async () => {
    const fixture = criar();
    http.expectOne((r) => r.url === historicoUrl).flush(pagina([]));
    digitarMotivo(fixture, 'Chamado #9');

    el(fixture, 'pedir')!.click();
    await fixture.whenStable();
    TestBed.tick();
    expect(hub.chamadas[0].metodo).toBe('IniciarSessao');
    expect(el(fixture, 'pedir')).toBeNull(); // formulário some durante a sessão

    hub.emitir('SessaoAtualizada', sessaoRemota('AGUARDANDO_ACEITE', { usuarioLocal: 'EMPRESA\\joao' }));
    TestBed.tick();
    expect(el(fixture, 'situacao')!.textContent).toContain('Aguardando EMPRESA\\joao permitir');

    hub.emitir('SessaoAtualizada', sessaoRemota('ATIVA', { usuarioLocal: 'EMPRESA\\joao' }));
    TestBed.tick();
    expect(el(fixture, 'situacao')!.textContent).toContain('vê a barra com o seu nome');
    expect(el(fixture, 'video')).not.toBeNull();

    el(fixture, 'encerrar')!.click();
    await fixture.whenStable();
    expect(hub.chamadas.at(-1)).toEqual({ metodo: 'EncerrarSessao', args: ['s1'] });

    hub.emitir('SessaoAtualizada', sessaoRemota('ENCERRADA', { mensagem: 'Encerrada pelo técnico.' }));
    TestBed.tick();
    expect(el(fixture, 'situacao')!.textContent).toContain('Encerrada pelo técnico.');
    // Histórico recarregado com a sessão terminada.
    http.expectOne((r) => r.url === historicoUrl).flush(pagina([sessaoRemota('ENCERRADA', { usuarioLocal: 'EMPRESA\\joao' })]));
    await fixture.whenStable();
    expect(el(fixture, 'historico')!.textContent).toContain('EMPRESA\\joao');
    expect(el(fixture, 'pedir')).not.toBeNull();
  });

  it('o vídeo toca mudo assim que a imagem chega (o atributo muted do template não basta para o autoplay)', async () => {
    const play = vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue(undefined);
    const fixture = criar();
    http.expectOne((r) => r.url === historicoUrl).flush(pagina([]));
    digitarMotivo(fixture, 'Chamado #9');
    el(fixture, 'pedir')!.click();
    await fixture.whenStable();
    hub.emitir('SessaoAtualizada', sessaoRemota('ATIVA'));
    TestBed.tick();
    expect(play).not.toHaveBeenCalled(); // sem imagem ainda

    const stream = {} as MediaStream;
    peers[0].ontrack!({ streams: [stream] } as unknown as RTCTrackEvent);
    TestBed.tick();

    const video = el(fixture, 'video') as HTMLVideoElement;
    expect(video.srcObject).toBe(stream);
    expect(video.muted).toBe(true);
    expect(play).toHaveBeenCalledTimes(1);
    play.mockRestore();
  });

  it('recusa do usuário aparece com o motivo', async () => {
    const fixture = criar();
    http.expectOne((r) => r.url === historicoUrl).flush(pagina([]));
    digitarMotivo(fixture, 'Chamado #9');
    el(fixture, 'pedir')!.click();
    await fixture.whenStable();

    hub.emitir('SessaoAtualizada', sessaoRemota('RECUSADA', { mensagem: 'EMPRESA\\joao negou o acesso.' }));
    TestBed.tick();

    expect(el(fixture, 'situacao')!.textContent).toContain('Recusada');
    expect(el(fixture, 'situacao')!.textContent).toContain('negou o acesso');
    http.expectOne((r) => r.url === historicoUrl).flush(pagina([]));
  });

  it('fechar a aba fecha o hub (o servidor encerra a sessão)', async () => {
    const fixture = criar();
    http.expectOne((r) => r.url === historicoUrl).flush(pagina([]));
    digitarMotivo(fixture, 'Chamado #9');
    el(fixture, 'pedir')!.click();
    await fixture.whenStable();

    fixture.destroy();
    await new Promise((r) => setTimeout(r, 0));

    expect(hub.parado).toBe(true);
  });
});
