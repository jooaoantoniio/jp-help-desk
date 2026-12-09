using System.Net;

namespace HelpDesk.Agent.Communication;

/// <summary>
/// Resposta do servidor que não adianta repetir logo em seguida: depende de ação humana
/// (novo token, reinstalação) ou de correção de configuração.
/// </summary>
public abstract class RecusaServidorException(string message, HttpStatusCode status) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}

/// <summary>Token de instalação inválido, expirado, revogado ou esgotado (401 no registro).</summary>
public sealed class TokenRegistroRecusadoException(string detalhe)
    : RecusaServidorException($"Token de instalação recusado pelo servidor: {detalhe}", HttpStatusCode.Unauthorized);

/// <summary>A chave pública deste computador já está registrada (409): o estado local foi perdido.</summary>
public sealed class ChaveJaRegistradaException(string detalhe)
    : RecusaServidorException($"Chave já registrada no servidor: {detalhe}", HttpStatusCode.Conflict);

/// <summary>Dados recusados pela validação do servidor (400).</summary>
public sealed class DadosRecusadosException(string detalhe)
    : RecusaServidorException($"Dados recusados pelo servidor: {detalhe}", HttpStatusCode.BadRequest);

/// <summary>O administrador revogou este dispositivo (403 na autenticação). Exige reinstalação.</summary>
public sealed class DispositivoRevogadoException(string detalhe)
    : RecusaServidorException($"Dispositivo revogado: {detalhe}", HttpStatusCode.Forbidden);

/// <summary>Assinatura/desafio recusado (401 na autenticação) — ex.: dispositivo apagado do servidor.</summary>
public sealed class AutenticacaoRecusadaException(string detalhe)
    : RecusaServidorException($"Autenticação recusada: {detalhe}", HttpStatusCode.Unauthorized);

/// <summary>Falha temporária (5xx, 429, resposta inesperada): tentar de novo com espera crescente.</summary>
public sealed class FalhaTemporariaException(string message) : Exception(message);
