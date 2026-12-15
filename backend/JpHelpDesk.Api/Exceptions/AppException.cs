namespace JpHelpDesk.Api.Exceptions;

/// <summary>
/// Exceção de negócio esperada, que deve virar uma resposta HTTP 4xx (e não um erro 500).
/// </summary>
public abstract class AppException(string message, int statusCode, string titulo) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Titulo { get; } = titulo;
}

/// <summary>Recurso inexistente (HTTP 404).</summary>
public class RecursoNaoEncontradoException(string message)
    : AppException(message, StatusCodes.Status404NotFound, "Recurso não encontrado");

/// <summary>Conflito com o estado atual, ex.: registro duplicado (HTTP 409).</summary>
public class ConflitoException(string message)
    : AppException(message, StatusCodes.Status409Conflict, "Conflito");

/// <summary>Requisição sem usuário autenticado válido (HTTP 401).</summary>
public class NaoAutenticadoException(string message)
    : AppException(message, StatusCodes.Status401Unauthorized, "Não autenticado");

/// <summary>Usuário autenticado sem permissão para a operação (HTTP 403).</summary>
public class AcessoNegadoException(string message)
    : AppException(message, StatusCodes.Status403Forbidden, "Acesso negado");

/// <summary>Operação que viola uma regra de negócio (HTTP 400).</summary>
public class RegraNegocioException(string message)
    : AppException(message, StatusCodes.Status400BadRequest, "Regra de negócio violada");

/// <summary>Conteúdo acima do limite (ex.: arquivo maior que 100 MB): 413, o mesmo que o Kestrel responde.</summary>
public class ConteudoGrandeDemaisException(string message)
    : AppException(message, StatusCodes.Status413PayloadTooLarge, "Conteúdo grande demais");

/// <summary>Muitos pedidos em pouco tempo (HTTP 429, o mesmo título do limitador de taxa do ASP.NET).</summary>
public class MuitosPedidosException(string message)
    : AppException(message, StatusCodes.Status429TooManyRequests, "Muitas requisições");

/// <summary>O computador não respondeu a tempo a um pedido feito pelo canal do agente (HTTP 504).</summary>
public class SemRespostaDoAgenteException(string message)
    : AppException(message, StatusCodes.Status504GatewayTimeout, "Sem resposta do computador");
