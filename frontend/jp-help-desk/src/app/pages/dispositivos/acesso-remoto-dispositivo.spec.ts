import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ResultadoPaginado } from '../../models/comum';
import { Dispositivo } from '../../models/dispositivo';
import { SessaoRemota } from '../../models/sessao-remota';
import { CRIAR_HUB_ACESSO_REMOTO, CRIAR_PEER } from '../../services/acesso-remoto.service';
import { HubFalso, PeerFalso, sessaoRemota } from '../../testing/acesso-remoto';
import { Usuario } from '../../models/usuario';
import { salvarSessao, usuarioTeste } from '../../testing/sessao';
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
    acessoNaoAssistidoHabilitado: false,
    gerenciamentoRemotoHabilitado: false,
    transferenciaArquivosHabilitado: false,
    sessoesWindows: [],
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

  describe('ver e controlar', () => {
    /** Vídeo 1920x1080 numa caixa 1000x1000 (faixas pretas de 218,75 px em cima e embaixo). */
    function prepararVideo(fixture: { nativeElement: HTMLElement }): HTMLVideoElement {
      const video = el(fixture, 'video') as HTMLVideoElement;
      Object.defineProperty(video, 'videoWidth', { value: 1920 });
      Object.defineProperty(video, 'videoHeight', { value: 1080 });
      video.getBoundingClientRect = () => ({ left: 0, top: 0, width: 1000, height: 1000 }) as DOMRect;
      return video;
    }

    function ponteiro(video: HTMLElement, tipo: string, x: number, y: number, button = 0): MouseEvent {
      const e = new MouseEvent(tipo, { clientX: x, clientY: y, button, bubbles: true, cancelable: true });
      video.dispatchEvent(e);
      return e;
    }

    function tecla(video: HTMLElement, tipo: 'keydown' | 'keyup', code: string): KeyboardEvent {
      const e = new KeyboardEvent(tipo, { code, bubbles: true, cancelable: true });
      video.dispatchEvent(e);
      return e;
    }

    async function sessaoComControle(d: Dispositivo = dispositivo) {
      hub.respostaIniciar = { sessao: sessaoRemota('SOLICITADA', { controle: true }), servidoresIce: [] };
      const fixture = criar(d);
      http.expectOne((r) => r.url === historicoUrl).flush(pagina([]));
      digitarMotivo(fixture, 'Chamado #9');
      const caixa = el(fixture, 'controle') as HTMLInputElement;
      caixa.checked = true;
      caixa.dispatchEvent(new Event('change'));
      TestBed.tick();
      expect(fixture.nativeElement.textContent).toContain('Só ver');
      el(fixture, 'pedir')!.click();
      await fixture.whenStable();
      TestBed.tick();
      const canal = peers[0].abrirCanal('entrada');
      hub.emitir('SessaoAtualizada', sessaoRemota('ATIVA', { controle: true, usuarioLocal: 'EMPRESA\\joao' }));
      TestBed.tick();
      return { fixture, canal, video: prepararVideo(fixture) };
    }

    it('pede com controle e manda mouse, roda e teclado sobre a imagem', async () => {
      const { fixture, canal, video } = await sessaoComControle();
      expect(hub.chamadas[0].args[0]).toEqual({ dispositivoId: 'd1', motivo: 'Chamado #9', controle: true, naoAssistido: false, sessaoWindows: null });
      expect(el(fixture, 'situacao')!.textContent).toContain('Você está controlando');
      expect(el(fixture, 'dica-controle')).not.toBeNull();
      expect(video.getAttribute('tabindex')).toBe('0');

      // Clique na faixa preta: nada vai.
      ponteiro(video, 'pointerdown', 500, 100);
      expect(canal.enviadas).toEqual([]);

      // Movimento: um por quadro, com o último ponto.
      ponteiro(video, 'pointermove', 250, 500);
      ponteiro(video, 'pointermove', 500, 500);
      expect(canal.enviadas).toEqual([]);
      await new Promise((r) => setTimeout(r, 40));
      expect(canal.json()).toEqual([{ t: 'm', x: 0.5, y: 0.5 }]);

      const apertar = ponteiro(video, 'pointerdown', 500, 500, 2);
      expect(apertar.defaultPrevented).toBe(true);
      expect(ponteiro(video, 'contextmenu', 500, 500, 2).defaultPrevented).toBe(true);
      ponteiro(video, 'pointerup', 5000, 5000, 2); // soltou fora do vídeo: preso na borda
      const roda = new WheelEvent('wheel', { deltaY: 100, deltaMode: 0, bubbles: true, cancelable: true });
      video.dispatchEvent(roda);
      expect(roda.defaultPrevented).toBe(true);

      const esc = tecla(video, 'keydown', 'Escape');
      expect(esc.defaultPrevented).toBe(true); // não fecha o diálogo nem aciona atalho do navegador
      tecla(video, 'keyup', 'Escape');
      video.dispatchEvent(new FocusEvent('blur'));

      expect(canal.json().slice(1)).toEqual([
        { t: 'b', b: 2, d: true, x: 0.5, y: 0.5 },
        { t: 'b', b: 2, d: false, x: 1, y: 1 },
        { t: 'w', d: -120, h: false },
        { t: 'k', c: 'Escape', d: true },
        { t: 'k', c: 'Escape', d: false },
        { t: 'r' },
      ]);
    });

    it('depois do "Só ver" do usuário, nada mais vai e o navegador volta ao normal', async () => {
      const { fixture, canal, video } = await sessaoComControle();
      hub.emitir('SessaoAtualizada', sessaoRemota('ATIVA', { controle: true, usuarioLocal: 'EMPRESA\\joao', controleRetiradoEm: '2026-12-12T10:00:00Z' }));
      TestBed.tick();

      expect(el(fixture, 'situacao')!.textContent).toContain('EMPRESA\\joao clicou em "Só ver"');
      expect(video.getAttribute('tabindex')).toBeNull();
      expect(tecla(video, 'keydown', 'KeyA').defaultPrevented).toBe(false);
      expect(ponteiro(video, 'contextmenu', 500, 500, 2).defaultPrevented).toBe(false);
      ponteiro(video, 'pointerdown', 500, 500);
      expect(canal.enviadas).toEqual([]);
    });

    it('Ctrl+Alt+Del só aparece com controle e com a trava do não assistido no computador', async () => {
      const semTrava = await sessaoComControle();
      expect(el(semTrava.fixture, 'ctrl-alt-del')).toBeNull();

      TestBed.resetTestingModule();
      hub = new HubFalso();
      peers = [];
      const { fixture, canal } = await sessaoComControle({ ...dispositivo, acessoNaoAssistidoHabilitado: true });
      el(fixture, 'ctrl-alt-del')!.click();
      expect(canal.json()).toEqual([{ t: 'cad' }]);

      // "Só ver" do usuário: o botão some e nada mais vai.
      hub.emitir('SessaoAtualizada', sessaoRemota('ATIVA', { controle: true, controleRetiradoEm: '2026-12-12T10:00:00Z' }));
      TestBed.tick();
      expect(el(fixture, 'ctrl-alt-del')).toBeNull();
    });

    it('sessão só de ver não captura o teclado nem o mouse, e o histórico mostra o modo', async () => {
      const fixture = criar();
      http.expectOne((r) => r.url === historicoUrl).flush(
        pagina([
          sessaoRemota('ENCERRADA', { id: 'a', controle: true, controleRetiradoEm: '2026-12-12T10:00:00Z' }),
          sessaoRemota('ENCERRADA', { id: 'b' }),
        ]),
      );
      await fixture.whenStable();
      const historico = el(fixture, 'historico')!.textContent!;
      expect(historico).toContain('ver e controlar (controle retirado pelo usuário)');
      expect(historico).toContain('só ver');

      digitarMotivo(fixture, 'Chamado #9');
      el(fixture, 'pedir')!.click();
      await fixture.whenStable();
      peers[0].abrirCanal('entrada'); // o navegador recusa: a sessão não pediu controle
      hub.emitir('SessaoAtualizada', sessaoRemota('ATIVA'));
      TestBed.tick();

      const video = prepararVideo(fixture);
      expect(hub.chamadas[0].args[0]).toEqual({ dispositivoId: 'd1', motivo: 'Chamado #9', controle: false, naoAssistido: false, sessaoWindows: null });
      expect(el(fixture, 'situacao')!.textContent).toContain('Você está vendo a tela');
      expect(tecla(video, 'keydown', 'KeyA').defaultPrevented).toBe(false);
      expect(el(fixture, 'dica-controle')).toBeNull();
    });
  });

  describe('sessão do Windows (4c)', () => {
    const tres: Dispositivo = {
      ...dispositivo,
      sessoesWindows: [
        { id: 1, usuario: 'EMPRESA\\joao', tipo: 'CONSOLE', estado: 'ATIVA' },
        { id: 3, usuario: 'EMPRESA\\maria', tipo: 'RDP', estado: 'ATIVA' },
        { id: 4, usuario: 'EMPRESA\\pedro', tipo: 'RDP', estado: 'DESCONECTADA' },
      ],
    };

    async function pedirCom(d: Dispositivo, escolher?: string) {
      const fixture = criar(d);
      http.expectOne((r) => r.url === historicoUrl).flush(pagina([]));
      digitarMotivo(fixture, 'Chamado #9');
      if (escolher !== undefined) {
        const lista = el(fixture, 'sessao-windows') as HTMLSelectElement;
        lista.value = escolher;
        lista.dispatchEvent(new Event('change'));
        TestBed.tick();
      }
      el(fixture, 'pedir')!.click();
      await fixture.whenStable();
      return fixture;
    }

    it('com uma sessão só não há escolha: o agente decide', async () => {
      const fixture = await pedirCom({ ...dispositivo, sessoesWindows: [tres.sessoesWindows[0]] });
      expect(el(fixture, 'sessao-windows')).toBeNull();
      expect(hub.chamadas[0].args[0]).toEqual(expect.objectContaining({ sessaoWindows: null }));
    });

    it('lista as sessões, desabilita a desconectada e começa pela tela física', () => {
      const fixture = criar(tres);
      http.expectOne((r) => r.url === historicoUrl).flush(pagina([]));
      TestBed.tick();

      const lista = el(fixture, 'sessao-windows') as HTMLSelectElement;
      const opcoes = [...lista.options];
      expect(opcoes.map((o) => o.textContent!.trim())).toEqual([
        'EMPRESA\\joao — tela física, sessão 1',
        'EMPRESA\\maria — Área de Trabalho Remota, sessão 3',
        'EMPRESA\\pedro — Área de Trabalho Remota, sessão 4 (desconectada — sem tela)',
      ]);
      expect(opcoes.map((o) => o.disabled)).toEqual([false, false, true]);
      expect(lista.value).toBe('1');
    });

    it('manda a sessão escolhida', async () => {
      await pedirCom(tres, '3');
      expect(hub.chamadas[0].args[0]).toEqual({
        dispositivoId: 'd1', motivo: 'Chamado #9', controle: false, naoAssistido: false, sessaoWindows: 3,
      });
    });

    it('sem escolha, prefere uma sessão com alguém à tela de login', async () => {
      await pedirCom({
        ...dispositivo,
        sessoesWindows: [{ id: 1, usuario: null, tipo: 'CONSOLE', estado: 'ATIVA' }, tres.sessoesWindows[1]],
      });
      expect(hub.chamadas[0].args[0]).toEqual(expect.objectContaining({ sessaoWindows: 3 }));
    });

    it('só desconectadas: não dá para pedir', () => {
      const fixture = criar({ ...dispositivo, sessoesWindows: [tres.sessoesWindows[2], { ...tres.sessoesWindows[2], id: 5 }] });
      http.expectOne((r) => r.url === historicoUrl).flush(pagina([]));
      digitarMotivo(fixture, 'Chamado #9');
      expect((el(fixture, 'pedir') as HTMLButtonElement).disabled).toBe(true);
    });
  });

  describe('não assistido', () => {
    const tecnico: Usuario = { ...usuarioTeste, id: 2, perfil: 'TECNICO', acessoNaoAssistido: true };
    const liberado: Dispositivo = { ...dispositivo, acessoNaoAssistidoHabilitado: true };

    afterEach(() => localStorage.clear());

    it('a opção só aparece com a permissão do técnico E a trava liberada no computador', () => {
      const casos: [Usuario, Dispositivo, boolean][] = [
        [tecnico, liberado, true],
        [{ ...tecnico, acessoNaoAssistido: false }, liberado, false],
        [tecnico, dispositivo, false],
        [{ ...tecnico, perfil: 'USUARIO' }, liberado, false],
      ];
      for (const [usuario, d, aparece] of casos) {
        TestBed.resetTestingModule();
        salvarSessao(30, usuario);
        const fixture = criar(d);
        http.expectOne((r) => r.url === historicoUrl).flush(pagina([]));
        expect(el(fixture, 'nao-assistido') !== null).toBe(aparece);
      }
    });

    it('pede sem aceite, avisa o técnico e o histórico mostra o tipo', async () => {
      salvarSessao(30, tecnico);
      hub.respostaIniciar = { sessao: sessaoRemota('SOLICITADA', { modo: 'NAO_ASSISTIDO', controle: true }), servidoresIce: [] };
      const fixture = criar(liberado);
      http.expectOne((r) => r.url === historicoUrl).flush(
        pagina([sessaoRemota('ENCERRADA', { id: 'a', modo: 'NAO_ASSISTIDO', controle: true })]),
      );
      await fixture.whenStable();
      expect(el(fixture, 'historico')!.textContent).toContain('não assistido, ver e controlar');

      digitarMotivo(fixture, 'Servidor de arquivos');
      for (const teste of ['controle', 'nao-assistido']) {
        const caixa = el(fixture, teste) as HTMLInputElement;
        caixa.checked = true;
        caixa.dispatchEvent(new Event('change'));
      }
      TestBed.tick();
      expect(el(fixture, 'aviso-nao-assistido')!.textContent).toContain('sem a pergunta ao usuário');

      el(fixture, 'pedir')!.click();
      await fixture.whenStable();
      TestBed.tick();
      expect(hub.chamadas[0].args[0]).toEqual({ dispositivoId: 'd1', motivo: 'Servidor de arquivos', controle: true, naoAssistido: true, sessaoWindows: null });

      hub.emitir('SessaoAtualizada', sessaoRemota('CONECTANDO', { modo: 'NAO_ASSISTIDO', controle: true }));
      TestBed.tick();
      expect(el(fixture, 'situacao')!.textContent).toContain('Acesso não assistido: conectando');
    });

    it('sem a permissão, nunca pede sem aceite (mesmo que o sinal tenha ficado marcado)', async () => {
      salvarSessao(30, { ...tecnico, acessoNaoAssistido: false });
      const fixture = criar(liberado);
      http.expectOne((r) => r.url === historicoUrl).flush(pagina([]));
      digitarMotivo(fixture, 'Chamado #9');
      (fixture.componentInstance as unknown as { naoAssistido: { set(v: boolean): void } }).naoAssistido.set(true);

      el(fixture, 'pedir')!.click();
      await fixture.whenStable();
      expect(hub.chamadas[0].args[0]).toEqual({ dispositivoId: 'd1', motivo: 'Chamado #9', controle: false, naoAssistido: false, sessaoWindows: null });
    });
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
