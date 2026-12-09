using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using JpHelpDesk.Api.Services.Security;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace JpHelpDesk.Api.Services.Agentes;

/// <summary>
/// Emite o JWT de curta duração usado pelo agente na conexão WSS (SignalR).
/// </summary>
/// <remarks>
/// Separado do token de usuário em dois níveis: audiência diferente ("JpHelpDesk.Agente") e chave de
/// assinatura diferente, derivada da chave principal por HKDF. Um token de agente não é aceito nos
/// endpoints de usuário, e um token de usuário não é aceito no hub dos agentes.
/// </remarks>
public class AgenteTokenService(IOptions<JwtOptions> options, TimeProvider timeProvider)
{
    public const string Audiencia = "JpHelpDesk.Agente";
    public static readonly TimeSpan Validade = TimeSpan.FromMinutes(15);

    /// <summary>Claims do token do agente.</summary>
    public static class Claims
    {
        public const string DispositivoId = JwtRegisteredClaimNames.Sub;
        public const string Tipo = "tipo";
        public const string TipoAgente = "agente";
    }

    private readonly JsonWebTokenHandler _handler = new();

    public TokenGerado GerarToken(Guid dispositivoId)
    {
        var config = options.Value;
        var agora = timeProvider.GetUtcNow();
        var expiraEm = agora.Add(Validade);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = config.Emissor,
            Audience = Audiencia,
            IssuedAt = agora.UtcDateTime,
            NotBefore = agora.UtcDateTime,
            Expires = expiraEm.UtcDateTime,
            Subject = new ClaimsIdentity(
            [
                new Claim(Claims.DispositivoId, dispositivoId.ToString("D")),
                new Claim(Claims.Tipo, Claims.TipoAgente),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
            ]),
            SigningCredentials = new SigningCredentials(CriarChave(config.ChaveSecreta), SecurityAlgorithms.HmacSha256)
        };

        return new TokenGerado(_handler.CreateToken(descriptor), expiraEm);
    }

    /// <summary>Chave dos tokens de agente: derivada (HKDF-SHA256) da chave principal, com contexto próprio.</summary>
    public static SymmetricSecurityKey CriarChave(string chavePrincipal) =>
        new(HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            Encoding.UTF8.GetBytes(chavePrincipal),
            outputLength: 32,
            salt: [],
            info: Encoding.UTF8.GetBytes("JpHelpDesk.Agente.Token.v1")));
}
