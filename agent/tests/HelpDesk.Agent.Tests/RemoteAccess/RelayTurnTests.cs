using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.RemoteAccess;
using Microsoft.Extensions.Logging.Abstractions;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;

namespace HelpDesk.Agent.Tests.RemoteAccess;

/// <summary>
/// Relay de verdade pelo coturn do docker-compose (ADR-015, parte 5): os dois lados só com candidatos do TURN, como
/// <c>iceTransportPolicy: relay</c> no navegador. Roda no CI (job "relay"), que sobe o coturn e informa
/// <c>JPHELPDESK_TURN_URL</c> e <c>JPHELPDESK_TURN_SEGREDO</c>; sem elas, é ignorado.
/// </summary>
/// <remarks>
/// A credencial é calculada como a API faz (<c>ServidoresIce</c>, formato "TURN REST API" do coturn; o teste do backend
/// confere a mesma fórmula). Aqui se prova que o coturn configurado a aceita, recusa as erradas e retransmite a mídia.
/// </remarks>
public class RelayTurnTests
{
    private static readonly TimeSpan Limite = TimeSpan.FromSeconds(30);
    private static readonly string? Url = Environment.GetEnvironmentVariable("JPHELPDESK_TURN_URL");
    private static readonly string? Segredo = Environment.GetEnvironmentVariable("JPHELPDESK_TURN_SEGREDO");

    private static void ExigirTurn() =>
        Assert.SkipWhen(string.IsNullOrEmpty(Url) || string.IsNullOrEmpty(Segredo),
            "Sem coturn (JPHELPDESK_TURN_URL/JPHELPDESK_TURN_SEGREDO): o relay é testado no CI.");

    /// <summary>Mesma fórmula da API: usuário "expira:sessão", senha Base64(HMAC-SHA1(segredo, usuário)).</summary>
    private static ServidorIce Credencial(Guid sessao, string segredo, DateTimeOffset expira)
    {
        var usuario = $"{expira.ToUnixTimeSeconds()}:{sessao:N}";
        var senha = Convert.ToBase64String(HMACSHA1.HashData(Encoding.UTF8.GetBytes(segredo), Encoding.UTF8.GetBytes(usuario)));
        return new ServidorIce([Url!], usuario, senha);
    }

    /// <summary>O navegador do técnico, também só pelo relay.</summary>
    private sealed class Navegador : IDisposable
    {
        public RTCPeerConnection Pc { get; }
        public ConcurrentQueue<byte[]> Quadros { get; } = new();
        public ConcurrentQueue<string> Candidatos { get; } = new();
        public TaskCompletionSource Conectado { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<RTCDataChannel> Canal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Navegador(ServidorIce servidor)
        {
            Pc = new RTCPeerConnection(new RTCConfiguration
            {
                iceServers = [new RTCIceServer { urls = servidor.Urls[0], username = servidor.Usuario, credential = servidor.Credencial }],
                iceTransportPolicy = RTCIceTransportPolicy.relay
            });
            var formato = new VideoFormat(VideoCodecsEnum.H264, ConexaoWebRtc.TipoPayloadH264, VideoFormat.DEFAULT_CLOCK_RATE, ConexaoWebRtc.ParametrosH264);
            Pc.addTrack(new MediaStreamTrack(formato, MediaStreamStatusEnum.RecvOnly));
            Pc.OnVideoFrameReceived += (_, _, quadro, _) => Quadros.Enqueue(quadro);
            Pc.ondatachannel += canal => Canal.TrySetResult(canal);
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

    private sealed record Par(ConexaoWebRtc Agente, Navegador Navegador, ConcurrentQueue<string> CandidatosAgente) : IDisposable
    {
        public void Dispose()
        {
            Agente.Dispose();
            Navegador.Dispose();
        }
    }

    private static async Task<Par> NegociarAsync(ServidorIce doAgente, ServidorIce doNavegador)
    {
        var sessao = Guid.NewGuid();
        var agente = new ConexaoWebRtc(sessao, [doAgente], NullLogger.Instance, controle: true, somenteRelay: true);
        var navegador = new Navegador(doNavegador);
        var candidatosAgente = new ConcurrentQueue<string>();

        agente.CandidatoLocal += s =>
        {
            candidatosAgente.Enqueue(s.Candidato!);
            navegador.Pc.addIceCandidate(new RTCIceCandidateInit { candidate = s.Candidato, sdpMid = s.SdpMid, sdpMLineIndex = (ushort)(s.SdpMLineIndex ?? 0) });
        };
        navegador.Pc.onicecandidate += c =>
        {
            if (c is not null)
            {
                navegador.Candidatos.Enqueue("candidate:" + c);
                agente.AdicionarCandidato("candidate:" + c, c.sdpMid, c.sdpMLineIndex);
            }
        };

        var oferta = await agente.CriarOfertaAsync();
        Assert.Equal(SetDescriptionResultEnum.OK, navegador.Pc.setRemoteDescription(new RTCSessionDescriptionInit { type = RTCSdpType.offer, sdp = oferta }));
        var resposta = navegador.Pc.createAnswer();
        await navegador.Pc.setLocalDescription(resposta);
        agente.AplicarResposta(resposta.sdp);
        return new Par(agente, navegador, candidatosAgente);
    }

    [Fact]
    public async Task Video_e_mouse_passam_pelo_coturn_com_a_credencial_temporaria_da_API()
    {
        ExigirTurn();
        var expira = DateTimeOffset.UtcNow.AddMinutes(10);
        using var par = await NegociarAsync(Credencial(Guid.NewGuid(), Segredo!, expira), Credencial(Guid.NewGuid(), Segredo!, expira));
        var agenteConectado = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        par.Agente.EstadoAlterado += e =>
        {
            if (e == EstadoConexaoVideo.Conectada)
            {
                agenteConectado.TrySetResult();
            }
        };
        var entradas = new ConcurrentQueue<string>();
        par.Agente.EntradaRecebida += entradas.Enqueue;

        await par.Navegador.Conectado.Task.WaitAsync(Limite);

        // Só candidatos do relay dos dois lados: a conexão só pode ter passado pelo coturn.
        Assert.NotEmpty(par.CandidatosAgente);
        Assert.All(par.CandidatosAgente, c => Assert.Contains(" typ relay", c));
        Assert.NotEmpty(par.Navegador.Candidatos);
        Assert.All(par.Navegador.Candidatos, c => Assert.Contains(" typ relay", c));

        // Agente → navegador: quadros H.264 (Annex B sintético; o codificador do Windows não existe no runner Linux).
        byte[] idr = [0, 0, 0, 1, 0x67, 0x42, 0xC0, 0x1F, 0, 0, 0, 1, 0x68, 0xCE, 0x3C, 0x80, 0, 0, 0, 1, 0x65, 0x88, 0x84, 0x21];
        for (var n = 0; n < 50 && par.Navegador.Quadros.IsEmpty; n++)
        {
            par.Agente.EnviarQuadro(90_000 / 15, idr);
            await Task.Delay(100);
        }
        Assert.NotEmpty(par.Navegador.Quadros);

        // Navegador → agente: mensagem de entrada pelo canal de dados (também pelo relay).
        var canal = await par.Navegador.Canal.Task.WaitAsync(Limite);
        await Esperar.AteAsync(() => canal.readyState == RTCDataChannelState.open, Limite);
        for (var n = 0; n < 50 && entradas.IsEmpty; n++)
        {
            canal.send("""{"t":"r"}""");
            await Task.Delay(100);
        }
        Assert.Contains("""{"t":"r"}""", entradas);
    }

    [Fact]
    public async Task Credencial_com_segredo_errado_ou_vencida_nao_ganha_relay()
    {
        ExigirTurn();
        var valida = DateTimeOffset.UtcNow.AddMinutes(10);
        ServidorIce[] recusadas =
        [
            Credencial(Guid.NewGuid(), Segredo + "-errado", valida),
            Credencial(Guid.NewGuid(), Segredo!, DateTimeOffset.UtcNow.AddMinutes(-1))
        ];

        foreach (var credencial in recusadas)
        {
            using var par = await NegociarAsync(credencial, credencial);
            await Task.Delay(TimeSpan.FromSeconds(8)); // tempo de sobra para a alocação no coturn

            Assert.Empty(par.CandidatosAgente); // sem alocação, não há candidato relay (e só relay vale)
            Assert.Empty(par.Navegador.Candidatos);
            Assert.False(par.Navegador.Conectado.Task.IsCompleted);
        }
    }
}
