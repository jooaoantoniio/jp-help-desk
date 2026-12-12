using System.Collections.Concurrent;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.RemoteAccess;
using HelpDesk.Agent.SessionHelper.Codificacao;
using Microsoft.Extensions.Logging.Abstractions;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;

namespace HelpDesk.Agent.Tests.RemoteAccess;

/// <summary>
/// WebRTC de verdade nesta máquina: a conexão do agente oferece H.264 e um segundo peer SIPSorcery faz o papel do
/// navegador (responde, troca candidatos, recebe e remonta os quadros). Os quadros são do codificador real.
/// </summary>
public class ConexaoWebRtcTests
{
    private static readonly TimeSpan Limite = TimeSpan.FromSeconds(20);

    private sealed class Navegador : IDisposable
    {
        public RTCPeerConnection Pc { get; } = new();
        public ConcurrentQueue<byte[]> Quadros { get; } = new();
        public TaskCompletionSource Conectado { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<RTCDataChannel> CanalRecebido { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Navegador()
        {
            var formato = new VideoFormat(VideoCodecsEnum.H264, ConexaoWebRtc.TipoPayloadH264, VideoFormat.DEFAULT_CLOCK_RATE, ConexaoWebRtc.ParametrosH264);
            Pc.addTrack(new MediaStreamTrack(formato, MediaStreamStatusEnum.RecvOnly));
            Pc.OnVideoFrameReceived += (_, _, quadro, _) => Quadros.Enqueue(quadro);
            Pc.ondatachannel += canal => CanalRecebido.TrySetResult(canal);
            Pc.onconnectionstatechange += e =>
            {
                if (e == RTCPeerConnectionState.connected)
                {
                    Conectado.TrySetResult();
                }
            };
        }

        public void Dispose()
        {
            Pc.close();
            Pc.Dispose();
        }
    }

    private static async Task<(ConexaoWebRtc Agente, Navegador Navegador, TaskCompletionSource AgenteConectado)> ConectarAsync(bool controle = false, Microsoft.Extensions.Logging.ILogger? logger = null)
    {
        var agente = new ConexaoWebRtc(Guid.NewGuid(), [], logger ?? NullLogger.Instance, controle);
        var navegador = new Navegador();
        var agenteConectado = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        agente.EstadoAlterado += e =>
        {
            if (e == EstadoConexaoVideo.Conectada)
            {
                agenteConectado.TrySetResult();
            }
        };

        // Candidatos nos dois sentidos, no formato que o servidor repassa (linha "candidate:...").
        agente.CandidatoLocal += s =>
        {
            Assert.StartsWith("candidate:", s.Candidato);
            navegador.Pc.addIceCandidate(new RTCIceCandidateInit { candidate = s.Candidato, sdpMid = s.SdpMid, sdpMLineIndex = (ushort)(s.SdpMLineIndex ?? 0) });
        };
        navegador.Pc.onicecandidate += c =>
        {
            if (c is not null)
            {
                agente.AdicionarCandidato("candidate:" + c, c.sdpMid, c.sdpMLineIndex);
            }
        };

        var oferta = await agente.CriarOfertaAsync();
        Assert.Contains("H264/90000", oferta);
        Assert.Contains("packetization-mode=1", oferta);
        Assert.Contains("a=sendonly", oferta);
        Assert.DoesNotContain("m=audio", oferta);
        Assert.Equal(controle, oferta.Contains("m=application")); // canal de dados só com controle

        Assert.Equal(SetDescriptionResultEnum.OK, navegador.Pc.setRemoteDescription(new RTCSessionDescriptionInit { type = RTCSdpType.offer, sdp = oferta }));
        var resposta = navegador.Pc.createAnswer();
        await navegador.Pc.setLocalDescription(resposta);
        agente.AplicarResposta(resposta.sdp);

        await Task.WhenAll(navegador.Conectado.Task, agenteConectado.Task).WaitAsync(Limite);
        return (agente, navegador, agenteConectado);
    }

    [Fact]
    public async Task Quadros_H264_reais_chegam_ao_outro_lado_comecando_pelo_quadro_chave()
    {
        CodificadorH264 codificador;
        try
        {
            codificador = new CodificadorH264(640, 360, 15, 1500);
        }
        catch (CodificadorIndisponivelException e)
        {
            Assert.Skip("Sem codificador H.264: " + e.Message);
            throw;
        }

        using var _ = codificador;
        var (agente, navegador, _) = await ConectarAsync();
        using (agente)
        using (navegador)
        {
            var nv12 = new byte[ConversorNv12.TamanhoNv12(640, 360)];
            for (var n = 0; n < 45 && navegador.Quadros.Count < 10; n++)
            {
                nv12[n * 97 % 640] = (byte)(n * 5); // muda a imagem a cada quadro
                if (codificador.Codificar(nv12, n * 10_000_000L / 15, forcarChave: n == 0) is { } quadro)
                {
                    agente.EnviarQuadro(90_000 / 15, quadro);
                }
                await Task.Delay(1000 / 15);
            }

            await Esperar.AteAsync(() => navegador.Quadros.Count >= 10, Limite);
            var primeiro = navegador.Quadros.First();
            Assert.Contains(AnnexB.NalIdr, AnnexB.TiposNal(primeiro));
            Assert.Contains(AnnexB.NalSps, AnnexB.TiposNal(primeiro));
        }
    }

    [Fact]
    public async Task Pedido_de_quadro_chave_do_navegador_PLI_chega_ao_agente()
    {
        var (agente, navegador, _) = await ConectarAsync();
        using (agente)
        using (navegador)
        {
            var pedidos = 0;
            agente.QuadroChavePedido += () => Interlocked.Increment(ref pedidos);

            // O navegador só sabe o SSRC do agente depois de receber algum pacote.
            agente.EnviarQuadro(6000, [0, 0, 0, 1, 0x65, 0x88, 0x84, 0x21]);
            await Esperar.AteAsync(() => navegador.Pc.VideoStream?.RemoteTrack?.Ssrc is > 0, Limite);

            var remoto = navegador.Pc.VideoStream!.RemoteTrack!.Ssrc;
            navegador.Pc.SendRtcpFeedback(SDPMediaTypesEnum.video,
                new RTCPFeedback(navegador.Pc.VideoStream.LocalTrack?.Ssrc ?? 1, remoto, PSFBFeedbackTypesEnum.PLI));

            await Esperar.AteAsync(() => Volatile.Read(ref pedidos) > 0, Limite);
        }
    }

    [Fact]
    public async Task Resposta_que_nao_combina_e_recusada()
    {
        using var agente = new ConexaoWebRtc(Guid.NewGuid(), [], NullLogger.Instance);
        await agente.CriarOfertaAsync();

        Assert.Throws<SinalInvalidoException>(() => agente.AplicarResposta("v=0\r\nisto não é SDP"));
    }

    [Fact]
    public void So_stun_e_turn_sem_TLS_sao_usados()
    {
        var aceitos = ConexaoWebRtc.ServidoresAceitos(
        [
            new ServidorIce(["stun:stun.exemplo:3478", "turns:turn.exemplo:5349"], null, null),
            new ServidorIce(["turn:turn.exemplo:3478?transport=udp", "http://x"], "1700000000:sessao", "segredo"),
        ]);

        Assert.Equal(["stun:stun.exemplo:3478", "turn:turn.exemplo:3478?transport=udp"], aceitos.Select(s => s.urls));
        Assert.Equal("1700000000:sessao", aceitos[1].username);
        Assert.Equal("segredo", aceitos[1].credential);
    }
    [Fact]
    public async Task Com_controle_o_navegador_recebe_o_canal_entrada_e_as_mensagens_chegam_ao_agente()
    {
        var (agente, navegador, _) = await ConectarAsync(controle: true);
        using (agente)
        using (navegador)
        {
            var recebidas = new ConcurrentQueue<string>();
            agente.EntradaRecebida += recebidas.Enqueue;

            var canal = await navegador.CanalRecebido.Task.WaitAsync(Limite);
            Assert.Equal(ConexaoWebRtc.NomeCanalEntrada, canal.label);
            await Esperar.AteAsync(() => canal.readyState == RTCDataChannelState.open, Limite);

            canal.send("""{"t":"k","c":"KeyA","d":true}""");
            canal.send("""{"t":"m","x":0.5,"y":0.5}""");
            canal.send(new string('x', ProtocoloEntrada.TamanhoMaximo + 1)); // grande demais: nem chega a ser lida

            await Esperar.AteAsync(() => recebidas.Count >= 2, Limite);
            await Task.Delay(200);
            Assert.Equal(["""{"t":"k","c":"KeyA","d":true}""", """{"t":"m","x":0.5,"y":0.5}"""], recebidas);
        }
    }

    [Fact]
    public async Task Canal_aberto_pelo_navegador_e_recusado_e_suas_mensagens_nunca_viram_entrada()
    {
        var log = new LoggerDeTeste();
        var (agente, navegador, _) = await ConectarAsync(controle: true, log);
        using (agente)
        using (navegador)
        {
            var recebidas = 0;
            agente.EntradaRecebida += _ => Interlocked.Increment(ref recebidas);
            await navegador.CanalRecebido.Task.WaitAsync(Limite);

            var intruso = await navegador.Pc.createDataChannel("outro-canal");
            await Esperar.AteAsync(() => log.Mensagens.Any(m =>
                m.Nivel == Microsoft.Extensions.Logging.LogLevel.Warning && m.Texto.Contains("outro-canal")), Limite);

            // O SIPSorcery não propaga o "fechado" ao outro lado; mesmo que a mensagem saia, ela não vira entrada:
            // só o canal "entrada" criado pelo agente é ouvido.
            if (intruso.readyState == RTCDataChannelState.open)
            {
                intruso.send("""{"t":"k","c":"KeyA","d":true}""");
            }
            await Task.Delay(500);

            Assert.Equal(0, recebidas); // mensagem em outro canal nunca vira entrada
        }
    }
}
