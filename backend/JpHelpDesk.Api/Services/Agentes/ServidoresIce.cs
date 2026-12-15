using System.Security.Cryptography;
using System.Text;
using JpHelpDesk.Api.DTOs.AcessoRemoto;
using Microsoft.Extensions.Options;

namespace JpHelpDesk.Api.Services.Agentes;

/// <summary>Configuração "AcessoRemoto" (appsettings / variáveis de ambiente).</summary>
public class AcessoRemotoOptions
{
    public const string Secao = "AcessoRemoto";

    /// <summary>Servidores STUN (ex.: "stun:turn.empresa.com:3478"). Vazio = só candidatos locais (mesma rede).</summary>
    public List<string> Stun { get; set; } = [];

    public TurnOptions Turn { get; set; } = new();

    public LimitePedidosOptions LimitePedidos { get; set; } = new();

    public class TurnOptions
    {
        /// <summary>URLs do coturn (ex.: "turn:turn.empresa.com:3478?transport=udp"). Vazio = sem relay.</summary>
        public List<string> Urls { get; set; } = [];

        /// <summary>
        /// Segredo compartilhado com o coturn (<c>static-auth-secret</c>). Nunca sai do servidor: o navegador e o
        /// agente recebem só credenciais derivadas, que expiram.
        /// </summary>
        public string? SegredoCompartilhado { get; set; }

        public int ValidadeMinutos { get; set; } = 10;
    }

    /// <summary>
    /// Freio contra pedidos repetidos (ADR-021). Cada pedido assistido abre a janela de aceite na tela do usuário:
    /// sem limite, um técnico (ou um script com a conta dele) poderia pedir de novo logo após cada "Não".
    /// Valor menor que 1 desliga a regra.
    /// </summary>
    public class LimitePedidosOptions
    {
        /// <summary>Pedidos por técnico no último minuto, somando todos os computadores (freio contra automação).</summary>
        public int PorTecnicoPorMinuto { get; set; } = 10;

        /// <summary>Pedidos do mesmo técnico ao mesmo computador dentro de <see cref="JanelaComputadorMinutos"/>.</summary>
        public int PorComputador { get; set; } = 3;

        public int JanelaComputadorMinutos { get; set; } = 10;
    }
}

/// <summary>
/// Servidores ICE de uma sessão. O TURN usa credenciais temporárias no formato "TURN REST API" do coturn
/// (<c>use-auth-secret</c>): usuário = "&lt;expira em, unix&gt;:&lt;sessão&gt;", senha = Base64(HMAC-SHA1(segredo, usuário)).
/// O coturn confere a assinatura e a validade sozinho, sem consultar a API — e uma credencial vazada vale só por
/// alguns minutos (ADR-015).
/// </summary>
public class ServidoresIce(IOptions<AcessoRemotoOptions> opcoes, TimeProvider timeProvider)
{
    public IReadOnlyList<ServidorIceResponse> Para(Guid sessaoId)
    {
        var o = opcoes.Value;
        var servidores = new List<ServidorIceResponse>();

        // Entradas em branco (variável de ambiente vazia no docker-compose) são ignoradas.
        List<string> stun = [.. o.Stun.Where(u => !string.IsNullOrWhiteSpace(u))];
        if (stun.Count > 0)
        {
            servidores.Add(new ServidorIceResponse(stun, null, null));
        }

        List<string> turn = [.. o.Turn.Urls.Where(u => !string.IsNullOrWhiteSpace(u))];
        if (turn.Count > 0 && !string.IsNullOrWhiteSpace(o.Turn.SegredoCompartilhado))
        {
            var expira = timeProvider.GetUtcNow().AddMinutes(o.Turn.ValidadeMinutos).ToUnixTimeSeconds();
            var usuario = $"{expira}:{sessaoId:N}";
            servidores.Add(new ServidorIceResponse(turn, usuario, Credencial(o.Turn.SegredoCompartilhado, usuario)));
        }

        return servidores;
    }

    public static string Credencial(string segredo, string usuario) =>
        Convert.ToBase64String(HMACSHA1.HashData(Encoding.UTF8.GetBytes(segredo), Encoding.UTF8.GetBytes(usuario)));
}
