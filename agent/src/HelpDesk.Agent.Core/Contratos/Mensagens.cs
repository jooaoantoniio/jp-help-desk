namespace HelpDesk.Agent.Core.Contratos;

// Corpos JSON trocados com o backend. Serializados em camelCase (JsonSerializerDefaults.Web).

/// <summary>Dados do computador enviados no registro e a cada conexão.</summary>
public record IdentificacaoAgente(
    string Hostname,
    string? Dominio,
    string SistemaOperacional,
    string VersaoSistema,
    string TipoInstalacao,
    string Arquitetura,
    string VersaoAgente,
    bool TerminalRemoto = false,
    bool AcessoNaoAssistido = false,
    IReadOnlyList<SessaoWindowsAgente>? Sessoes = null,
    bool GerenciamentoRemoto = false,
    bool TransferenciaArquivos = false);

public record RegistroAgenteRequest(
    string TokenRegistro,
    string ChavePublica,
    string Hostname,
    string? Dominio,
    string SistemaOperacional,
    string VersaoSistema,
    string TipoInstalacao,
    string Arquitetura,
    string VersaoAgente)
{
    public static RegistroAgenteRequest Criar(string token, byte[] chavePublica, IdentificacaoAgente id) => new(
        token, Convert.ToBase64String(chavePublica), id.Hostname, id.Dominio, id.SistemaOperacional,
        id.VersaoSistema, id.TipoInstalacao, id.Arquitetura, id.VersaoAgente);
}

public record RegistroAgenteResponse(Guid DispositivoId);

public record DesafioAgenteRequest(Guid DispositivoId);

public record DesafioAgenteResponse(string Desafio, DateTimeOffset ExpiraEm);

public record AutenticacaoAgenteRequest(Guid DispositivoId, string Desafio, string Assinatura);

public record AutenticacaoAgenteResponse(string Token, DateTimeOffset ExpiraEm);

/// <summary>Registro de log enviado ao servidor (somente WARNING, ERROR, CRITICAL).</summary>
public record LogAgenteEntrada(string Nivel, string Origem, string Mensagem, DateTimeOffset OcorridoEm);
