using System.Text;
using HelpDesk.Agent.Core.Contratos;
using Microsoft.Extensions.Logging;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;

namespace HelpDesk.Agent.RemoteAccess;

/// <summary>Situação da conexão de vídeo (resumo do RTCPeerConnectionState).</summary>
public enum EstadoConexaoVideo
{
    Conectando,
    Conectada,
    Encerrada,
}

/// <summary>Conexão de vídeo com o navegador do técnico (abstração para testar a sessão sem rede).</summary>
public interface IConexaoVideo : IDisposable
{
    /// <summary>Candidato ICE local para mandar ao navegador.</summary>
    event Action<SinalSessaoRemota>? CandidatoLocal;

    event Action<EstadoConexaoVideo>? EstadoAlterado;

    /// <summary>O navegador pediu um quadro-chave (RTCP PLI/FIR: entrou agora ou perdeu pacotes).</summary>
    event Action? QuadroChavePedido;

    /// <summary>Mensagem de mouse/teclado do navegador (texto bruto, ainda não validado). Só existe com controle.</summary>
    event Action<string>? EntradaRecebida;

    /// <summary>O canal de entrada fechou (o navegador saiu ou parou de controlar): soltar o que estiver pressionado.</summary>
    event Action? EntradaEncerrada;

    /// <summary>Cria a oferta SDP (envio de vídeo H.264 e, com controle, o canal de dados "entrada").</summary>
    Task<string> CriarOfertaAsync();

    /// <exception cref="SinalInvalidoException">Resposta que não combina com a oferta.</exception>
    void AplicarResposta(string sdp);

    void AdicionarCandidato(string candidato, string? sdpMid, int? sdpMLineIndex);

    /// <param name="duracao90kHz">Tempo desde o quadro anterior em unidades do relógio RTP de vídeo (90 kHz).</param>
    void EnviarQuadro(uint duracao90kHz, byte[] annexB);
}

public sealed class SinalInvalidoException(string mensagem) : Exception(mensagem);

/// <summary>
/// WebRTC com SIPSorcery: uma trilha de vídeo H.264 só de envio, sem áudio. Com controle, também o canal de dados
/// "entrada" (SCTP sobre DTLS, cifrado como o vídeo) para mouse e teclado — criado pelo agente; canais abertos pelo
/// navegador são fechados. A mídia sai cifrada por DTLS-SRTP direto para o navegador (ou pelo TURN, que só retransmite
/// pacotes cifrados).
/// </summary>
public sealed class ConexaoWebRtc : IConexaoVideo
{
    /// <summary>Nome do canal de dados de mouse e teclado.</summary>
    public const string NomeCanalEntrada = "entrada";

    /// <summary>
    /// H.264 Constrained Baseline (o que o codificador gera) em packetization-mode 1, o par que todos os navegadores
    /// aceitam. O nível anunciado é o 3.1 (42e01f), o mais comum; os navegadores decodificam níveis maiores
    /// (1080p) com level-asymmetry-allowed.
    /// </summary>
    public const string ParametrosH264 = "level-asymmetry-allowed=1;packetization-mode=1;profile-level-id=42e01f";

    public const int TipoPayloadH264 = 96;

    private readonly RTCPeerConnection _pc;
    private readonly ILogger _logger;
    private readonly bool _controle;
    private RTCDataChannel? _canalEntrada;
    private int _encerrada;

    public event Action<SinalSessaoRemota>? CandidatoLocal;
    public event Action<EstadoConexaoVideo>? EstadoAlterado;
    public event Action? QuadroChavePedido;
    public event Action<string>? EntradaRecebida;
    public event Action? EntradaEncerrada;

    /// <param name="controle">O usuário permitiu mouse e teclado: cria o canal "entrada" na oferta.</param>
    public ConexaoWebRtc(Guid sessaoId, IReadOnlyList<ServidorIce> servidores, ILogger logger, bool controle = false)
        : this(sessaoId, servidores, logger, controle, somenteRelay: false)
    {
    }

    /// <param name="somenteRelay">
    /// Só candidatos pelo TURN (como <c>iceTransportPolicy: relay</c> no navegador). Usado pelo teste do relay no CI
    /// para provar que o caminho pelo coturn funciona; em produção o ICE escolhe o melhor caminho.
    /// </param>
    internal ConexaoWebRtc(Guid sessaoId, IReadOnlyList<ServidorIce> servidores, ILogger logger, bool controle, bool somenteRelay)
    {
        _logger = logger;
        _controle = controle;
        _pc = new RTCPeerConnection(new RTCConfiguration
        {
            iceServers = ServidoresAceitos(servidores),
            iceTransportPolicy = somenteRelay ? RTCIceTransportPolicy.relay : RTCIceTransportPolicy.all
        });

        var formato = new VideoFormat(VideoCodecsEnum.H264, TipoPayloadH264, VideoFormat.DEFAULT_CLOCK_RATE, ParametrosH264);
        _pc.addTrack(new MediaStreamTrack(formato, MediaStreamStatusEnum.SendOnly));

        _pc.onicecandidate += candidato =>
        {
            if (candidato is null)
            {
                return;
            }
            CandidatoLocal?.Invoke(new SinalSessaoRemota(sessaoId, TiposSinal.Candidato,
                null, "candidate:" + candidato.ToString(), candidato.sdpMid, candidato.sdpMLineIndex));
        };

        _pc.onconnectionstatechange += estado =>
        {
            _logger.LogInformation("Conexão WebRTC da sessão {SessaoId}: {Estado}.", sessaoId, estado);
            switch (estado)
            {
                case RTCPeerConnectionState.connected:
                    EstadoAlterado?.Invoke(EstadoConexaoVideo.Conectada);
                    break;
                case RTCPeerConnectionState.failed or RTCPeerConnectionState.closed or RTCPeerConnectionState.disconnected:
                    if (Interlocked.Exchange(ref _encerrada, 1) == 0)
                    {
                        EstadoAlterado?.Invoke(EstadoConexaoVideo.Encerrada);
                    }
                    break;
            }
        };

        // O navegador não abre canais: só o "entrada" do próprio agente existe.
        _pc.ondatachannel += canal =>
        {
            _logger.LogWarning("Canal de dados \"{Canal}\" aberto pelo navegador na sessão {SessaoId}: fechado.", canal.label, sessaoId);
            canal.close();
        };

        _pc.OnReceiveReport += (_, midia, pacote) =>
        {
            if (midia == SDPMediaTypesEnum.video && pacote.FeedbackMessages?.Any(PedeQuadroChave) == true)
            {
                QuadroChavePedido?.Invoke();
            }
        };
    }

    private static bool PedeQuadroChave(RTCPFeedback f) =>
        f.Header.PacketType == RTCPReportTypesEnum.PSFB
        && f.Header.PayloadFeedbackMessageType is PSFBFeedbackTypesEnum.PLI or PSFBFeedbackTypesEnum.FIR;

    /// <summary>
    /// Só <c>stun:</c> e <c>turn:</c>. O SIPSorcery não valida o certificado em <c>turns:</c> (TLS), então esse esquema
    /// é descartado em vez de dar uma falsa sensação de segurança (ADR-015). A mídia é cifrada de ponta a ponta de
    /// qualquer forma.
    /// </summary>
    internal static List<RTCIceServer> ServidoresAceitos(IReadOnlyList<ServidorIce> servidores) =>
    [
        .. from s in servidores
           from url in s.Urls
           where url.StartsWith("stun:", StringComparison.OrdinalIgnoreCase) || url.StartsWith("turn:", StringComparison.OrdinalIgnoreCase)
           select new RTCIceServer { urls = url, username = s.Usuario, credential = s.Credencial }
    ];

    public async Task<string> CriarOfertaAsync()
    {
        if (_controle && _canalEntrada is null)
        {
            _canalEntrada = await _pc.createDataChannel(NomeCanalEntrada, new RTCDataChannelInit { ordered = true });
            _canalEntrada.onmessage += (_, protocolo, dados) =>
            {
                if (protocolo == DataChannelPayloadProtocols.WebRTC_String && dados.Length <= ProtocoloEntrada.TamanhoMaximo)
                {
                    EntradaRecebida?.Invoke(Encoding.UTF8.GetString(dados));
                }
            };
            _canalEntrada.onclose += () => EntradaEncerrada?.Invoke();
        }

        var oferta = _pc.createOffer();
        await _pc.setLocalDescription(oferta);
        return oferta.sdp;
    }

    public void AplicarResposta(string sdp)
    {
        var resultado = _pc.setRemoteDescription(new RTCSessionDescriptionInit { type = RTCSdpType.answer, sdp = sdp });
        if (resultado != SetDescriptionResultEnum.OK)
        {
            throw new SinalInvalidoException($"Resposta do navegador recusada ({resultado}).");
        }
    }

    public void AdicionarCandidato(string candidato, string? sdpMid, int? sdpMLineIndex)
    {
        if (string.IsNullOrWhiteSpace(candidato))
        {
            return; // fim dos candidatos do navegador
        }

        _pc.addIceCandidate(new RTCIceCandidateInit
        {
            candidate = candidato,
            sdpMid = sdpMid,
            sdpMLineIndex = (ushort)(sdpMLineIndex ?? 0)
        });
    }

    public void EnviarQuadro(uint duracao90kHz, byte[] annexB)
    {
        if (_pc.connectionState == RTCPeerConnectionState.connected)
        {
            _pc.SendVideo(duracao90kHz, annexB);
        }
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _encerrada, 1);
        _pc.close();
        _pc.Dispose();
    }
}
