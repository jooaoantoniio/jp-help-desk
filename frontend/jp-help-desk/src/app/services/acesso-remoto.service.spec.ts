import { HubFalso, iniciada, PeerFalso, sessaoRemota } from '../testing/acesso-remoto';
import { mensagemHub, SessaoAcessoRemoto } from './acesso-remoto.service';

const esperar = () => new Promise((r) => setTimeout(r, 0));

describe('SessaoAcessoRemoto', () => {
  let hub: HubFalso;
  let peers: PeerFalso[];
  let sessao: SessaoAcessoRemoto;

  beforeEach(() => {
    hub = new HubFalso();
    peers = [];
    sessao = new SessaoAcessoRemoto(
      async () => hub,
      (config) => {
        const peer = new PeerFalso(config);
        peers.push(peer);
        return peer as unknown as RTCPeerConnection;
      },
      () => 'jwt',
    );
  });

  it('pede a sessão com o motivo e usa os servidores ICE recebidos', async () => {
    hub.respostaIniciar = iniciada([
      { urls: ['stun:turn.empresa:3478'], usuario: null, credencial: null },
      { urls: ['turn:turn.empresa:3478'], usuario: '1700:s1', credencial: 'abc' },
    ]);

    await sessao.iniciar('d1', '  Chamado #9  ');

    expect(hub.chamadas[0]).toEqual({ metodo: 'IniciarSessao', args: [{ dispositivoId: 'd1', motivo: 'Chamado #9', controle: false, naoAssistido: false, sessaoWindows: null }] });
    expect(sessao.etapa()).toBe('em-andamento');
    expect(sessao.sessao()?.status).toBe('SOLICITADA');
    expect(peers[0].config.iceServers).toEqual([
      { urls: ['stun:turn.empresa:3478'] },
      { urls: ['turn:turn.empresa:3478'], username: '1700:s1', credential: 'abc' },
    ]);
  });

  it('responde à oferta do agente, aplica candidatos que chegaram antes e envia os próprios', async () => {
    await sessao.iniciar('d1', 'Chamado #9');
    const peer = peers[0];

    // Candidato antes da oferta: guardado.
    hub.emitir('Sinal', { sessaoId: 's1', tipo: 'candidate', candidato: 'candidate:1 1 udp 1 10.0.0.5 5000 typ host', sdpMid: '0', sdpMLineIndex: 0 });
    await esperar();
    expect(peer.candidatos).toEqual([]);

    hub.emitir('Sinal', { sessaoId: 's1', tipo: 'offer', sdp: 'v=0 oferta' });
    await esperar();

    expect(peer.remoteDescription).toEqual({ type: 'offer', sdp: 'v=0 oferta' });
    expect(hub.sinaisEnviados()).toContainEqual({ sessaoId: 's1', tipo: 'answer', sdp: 'v=0 resposta-do-navegador' });
    expect(peer.candidatos).toEqual([{ candidate: 'candidate:1 1 udp 1 10.0.0.5 5000 typ host', sdpMid: '0', sdpMLineIndex: 0 }]);

    // Candidato local do navegador vai para o agente.
    peer.onicecandidate!({ candidate: { candidate: 'candidate:2 1 udp 1 10.0.0.9 6000 typ host', sdpMid: '0', sdpMLineIndex: 0 } } as RTCPeerConnectionIceEvent);
    expect(hub.sinaisEnviados()).toContainEqual({
      sessaoId: 's1', tipo: 'candidate', candidato: 'candidate:2 1 udp 1 10.0.0.9 6000 typ host', sdpMid: '0', sdpMLineIndex: 0,
    });
  });

  it('com controle: o canal "entrada" do agente só vale com a sessão ativa, e o "Só ver" do usuário corta o envio', async () => {
    hub.respostaIniciar = { sessao: sessaoRemota('SOLICITADA', { controle: true }), servidoresIce: [] };
    await sessao.iniciar('d1', 'Chamado #9', true);
    expect(hub.chamadas[0].args[0]).toEqual({ dispositivoId: 'd1', motivo: 'Chamado #9', controle: true, naoAssistido: false, sessaoWindows: null });

    const canal = peers[0].abrirCanal('entrada');
    expect(sessao.controlando()).toBe(false); // ainda conectando
    expect(sessao.enviarEntrada('{"t":"r"}')).toBe(false);

    hub.emitir('SessaoAtualizada', sessaoRemota('ATIVA', { controle: true }));
    expect(sessao.controlando()).toBe(true);
    expect(sessao.enviarEntrada('{"t":"m","x":0.5,"y":0.5}')).toBe(true);
    expect(canal.json()).toEqual([{ t: 'm', x: 0.5, y: 0.5 }]);

    hub.emitir('SessaoAtualizada', sessaoRemota('ATIVA', { controle: true, controleRetiradoEm: '2026-12-12T10:00:00Z' }));
    expect(sessao.controlando()).toBe(false);
    expect(sessao.enviarEntrada('{"t":"r"}')).toBe(false);
    expect(canal.enviadas).toHaveLength(1);

    await sessao.encerrar();
    expect(canal.readyState).toBe('closed');
  });

  it('recusa canais que não são o de entrada de uma sessão com controle', async () => {
    await sessao.iniciar('d1', 'Chamado #9'); // só ver
    const semControle = peers[0].abrirCanal('entrada');
    hub.emitir('SessaoAtualizada', sessaoRemota('ATIVA'));
    expect(semControle.readyState).toBe('closed');
    expect(sessao.controlando()).toBe(false);
    expect(sessao.enviarEntrada('{"t":"r"}')).toBe(false);

    await sessao.descartar();
    hub = new HubFalso();
    hub.respostaIniciar = { sessao: sessaoRemota('SOLICITADA', { controle: true }), servidoresIce: [] };
    const outra = new SessaoAcessoRemoto(async () => hub, (c) => { const p = new PeerFalso(c); peers.push(p); return p as unknown as RTCPeerConnection; }, () => 'jwt');
    await outra.iniciar('d1', 'Chamado #9', true);
    hub.emitir('SessaoAtualizada', sessaoRemota('ATIVA', { controle: true }));
    const intruso = peers[1].abrirCanal('arquivos');
    const entrada = peers[1].abrirCanal('entrada');
    const segunda = peers[1].abrirCanal('entrada');
    expect(intruso.readyState).toBe('closed');
    expect(segunda.readyState).toBe('closed');
    expect(entrada.readyState).toBe('open');
    expect(outra.controlando()).toBe(true);

    // O agente fechou o canal: para de controlar sem derrubar a sessão.
    entrada.close();
    expect(outra.controlando()).toBe(false);
    expect(outra.etapa()).toBe('em-andamento');
  });

  it('ignora sinais de outra sessão', async () => {
    await sessao.iniciar('d1', 'Chamado #9');

    hub.emitir('Sinal', { sessaoId: 'outra', tipo: 'offer', sdp: 'v=0 intrusa' });
    await esperar();

    expect(peers[0].remoteDescription).toBeNull();
    expect(hub.sinaisEnviados()).toEqual([]);
  });

  it('expõe o vídeo recebido e o descarta quando a sessão termina', async () => {
    await sessao.iniciar('d1', 'Chamado #9');
    const stream = {} as MediaStream;
    peers[0].ontrack!({ streams: [stream] } as unknown as RTCTrackEvent);
    expect(sessao.video()).toBe(stream);

    hub.emitir('SessaoAtualizada', sessaoRemota('ENCERRADA', { mensagem: 'Encerrada por EMPRESA\\joao na barra de acesso remoto.' }));

    expect(sessao.etapa()).toBe('terminada');
    expect(sessao.video()).toBeNull();
    expect(peers[0].fechado).toBe(true);
  });

  it('mostra a mensagem da regra de negócio do servidor', async () => {
    hub.respostaIniciar = new Error(
      "An unexpected error occurred invoking 'IniciarSessao' on the server. HubException: Já existe uma sessão de acesso remoto neste computador (Ana).",
    );

    await sessao.iniciar('d1', 'Chamado #9');

    expect(sessao.erro()).toBe('Já existe uma sessão de acesso remoto neste computador (Ana).');
    expect(sessao.etapa()).toBe('terminada');
  });

  it('encerrar avisa o servidor e fecha o vídeo; descartar fecha o hub', async () => {
    await sessao.iniciar('d1', 'Chamado #9');
    hub.emitir('SessaoAtualizada', sessaoRemota('ATIVA'));

    await sessao.encerrar();
    expect(hub.chamadas.at(-1)).toEqual({ metodo: 'EncerrarSessao', args: ['s1'] });
    expect(peers[0].fechado).toBe(true);

    await sessao.descartar();
    expect(hub.parado).toBe(true);
  });

  it('queda do hub durante a sessão vira erro', async () => {
    await sessao.iniciar('d1', 'Chamado #9');

    hub.fechar!(new Error('caiu'));

    expect(sessao.erro()).toContain('conexão com o servidor caiu');
    expect(sessao.etapa()).toBe('terminada');
  });

  it('extrai a mensagem do HubException e trata falta de permissão', () => {
    expect(mensagemHub(new Error('... HubException: O computador está offline.'))).toBe('O computador está offline.');
    expect(mensagemHub(new Error('Failed to start the connection: Error: 401'))).toContain('Sem permissão');
  });
});
