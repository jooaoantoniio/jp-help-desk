using System.ComponentModel.DataAnnotations;
using JpHelpDesk.Api.DTOs.Agentes;
using JpHelpDesk.Api.DTOs.Common;
using JpHelpDesk.Api.Models;

namespace JpHelpDesk.Api.DTOs.Dispositivos;

/// <summary>Filtros da listagem de dispositivos.</summary>
public class DispositivoQuery : PaginacaoQuery
{
    /// <summary>Texto contido no hostname, domínio ou sistema operacional.</summary>
    public string? Busca { get; set; }

    /// <summary>true = conectados agora; false = desconectados. Vazio retorna todos.</summary>
    public bool? Online { get; set; }

    /// <summary>true = em uso (padrão); false = revogados. Vazio retorna todos.</summary>
    public bool? Ativo { get; set; } = true;
}

/// <summary>Dispositivo (computador com o agente) retornado pela API.</summary>
public record DispositivoResponse(
    Guid Id,
    string Hostname,
    string? Dominio,
    string SistemaOperacional,
    string VersaoSistema,
    string TipoInstalacao,
    string Arquitetura,
    string VersaoAgente,
    bool Online,
    DateTimeOffset? UltimoContatoEm,
    string? UltimoIp,
    DateTimeOffset RegistradoEm,
    bool Ativo,
    DateTimeOffset? RevogadoEm,
    string ImpressaoDigitalChave,
    bool TerminalRemotoHabilitado,
    bool AcessoNaoAssistidoHabilitado,
    IReadOnlyList<SessaoWindowsAgente> SessoesWindows,
    bool GerenciamentoRemotoHabilitado,
    bool TransferenciaArquivosHabilitado)
{
    // sessoes: as do Windows informadas pelo agente conectado (ignoradas se offline ou revogado).
    public static DispositivoResponse FromEntity(Dispositivo d, bool online, IReadOnlyList<SessaoWindowsAgente>? sessoes = null) => new(
        d.Id, d.Hostname, d.Dominio, d.SistemaOperacional, d.VersaoSistema, d.TipoInstalacao, d.Arquitetura,
        d.VersaoAgente, online && d.Ativo, d.UltimoContatoEm, d.UltimoIp, d.RegistradoEm, d.Ativo, d.RevogadoEm,
        d.ImpressaoDigitalChave, d.TerminalRemotoHabilitado, d.AcessoNaoAssistidoHabilitado,
        online && d.Ativo ? sessoes ?? [] : [],
        d.GerenciamentoRemotoHabilitado,
        d.TransferenciaArquivosHabilitado);
}

/// <summary>Contagem para o cabeçalho da tela de dispositivos.</summary>
public record ResumoDispositivosResponse(int Total, int Online, int Offline);

public record LogAgenteResponse(long Id, string Nivel, string Origem, string Mensagem, DateTimeOffset OcorridoEm, DateTimeOffset RecebidoEm)
{
    public static LogAgenteResponse FromEntity(LogAgente l) => new(l.Id, l.Nivel, l.Origem, l.Mensagem, l.OcorridoEm, l.RecebidoEm);
}

/// <summary>Dados para criar um token de instalação do agente.</summary>
public class TokenRegistroRequest
{
    /// <summary>Para que serve o token (ex.: "Filial Centro" ou "Servidores do datacenter").</summary>
    /// <example>Notebooks do financeiro</example>
    [Required(ErrorMessage = "A descrição é obrigatória.")]
    [TamanhoTexto(100, MinimumLength = 3, ErrorMessage = "A descrição deve ter entre 3 e 100 caracteres.")]
    public string Descricao { get; set; } = string.Empty;

    /// <summary>Validade em horas (1 a 720 = 30 dias).</summary>
    [Range(1, 720, ErrorMessage = "A validade deve estar entre 1 e 720 horas.")]
    public int ValidadeHoras { get; set; } = 24;

    /// <summary>Quantos computadores podem se registrar com o token (1 a 1000).</summary>
    [Range(1, 1000, ErrorMessage = "O número de usos deve estar entre 1 e 1000.")]
    public int UsosMaximos { get; set; } = 1;
}

public record TokenRegistroResponse(
    int Id,
    string Descricao,
    string Prefixo,
    int UsosMaximos,
    int Usos,
    DateTimeOffset CriadoEm,
    DateTimeOffset ExpiraEm,
    DateTimeOffset? RevogadoEm,
    ReferenciaResponse CriadoPor,
    bool Valido)
{
    public static TokenRegistroResponse FromEntity(TokenRegistroAgente t, DateTimeOffset agora) => new(
        t.Id, t.Descricao, t.Prefixo, t.UsosMaximos, t.Usos, t.CriadoEm, t.ExpiraEm, t.RevogadoEm,
        new ReferenciaResponse(t.CriadoPorId, t.CriadoPor?.Nome ?? string.Empty), t.EstaValido(agora));
}

/// <summary>Token recém-criado: a única resposta que contém o valor do token.</summary>
public record TokenRegistroCriadoResponse(string Token, TokenRegistroResponse Dados);

/// <summary>Filtros da trilha de auditoria (a tela e a exportação CSV usam os mesmos).</summary>
public class AuditoriaQuery : PaginacaoQuery, IValidatableObject
{
    public const int TamanhoMaximoTexto = 200;

    public Guid? DispositivoId { get; set; }

    /// <summary>Quem fez a ação.</summary>
    public int? UsuarioId { get; set; }

    /// <summary>Somente ações sem pessoa: as do agente e as automáticas do sistema (alertas, por exemplo).</summary>
    public bool SemUsuario { get; set; }

    /// <summary>Código exato da ação (ex.: SERVICO_PARADO).</summary>
    public string? Acao { get; set; }

    /// <summary>Grupo de ações (ex.: "Terminal remoto"); ver GET api/dispositivos/auditoria/opcoes.</summary>
    public string? Grupo { get; set; }

    /// <summary>Ocorridos a partir desta data/hora (ISO 8601).</summary>
    public DateTimeOffset? De { get; set; }

    /// <summary>Ocorridos até esta data/hora (ISO 8601).</summary>
    public DateTimeOffset? Ate { get; set; }

    /// <summary>Trecho contido nos detalhes (comando, caminho, motivo...).</summary>
    public string? Texto { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (De.HasValue && Ate.HasValue && De > Ate)
        {
            yield return new ValidationResult("A data inicial deve ser menor ou igual à data final.", [nameof(De), nameof(Ate)]);
        }

        if (SemUsuario && UsuarioId.HasValue)
        {
            yield return new ValidationResult("Escolha um usuário ou \"sem usuário\", não os dois.", [nameof(UsuarioId), nameof(SemUsuario)]);
        }

        if (!string.IsNullOrEmpty(Acao) && !CatalogoAuditoria.Existe(Acao))
        {
            yield return new ValidationResult("Ação de auditoria desconhecida.", [nameof(Acao)]);
        }

        if (!string.IsNullOrEmpty(Grupo) && !CatalogoAuditoria.GrupoExiste(Grupo))
        {
            yield return new ValidationResult("Grupo de ações desconhecido.", [nameof(Grupo)]);
        }

        if (Texto?.Length > TamanhoMaximoTexto)
        {
            yield return new ValidationResult($"O texto da busca deve ter no máximo {TamanhoMaximoTexto} caracteres.", [nameof(Texto)]);
        }
    }
}

/// <summary>Um evento já com os nomes de quem fez e do computador (que pode ter sido apagado: aí só fica o Id).</summary>
public record LinhaAuditoria(
    long Id,
    string Acao,
    int? UsuarioId,
    string? UsuarioNome,
    Guid? DispositivoId,
    string? Hostname,
    string Detalhes,
    string? Ip,
    DateTimeOffset OcorridoEm);

public record EventoAuditoriaResponse(
    long Id,
    string Acao,
    string AcaoDescricao,
    ReferenciaResponse? Usuario,
    Guid? DispositivoId,
    string? Hostname,
    string Detalhes,
    string? Ip,
    DateTimeOffset OcorridoEm)
{
    public static EventoAuditoriaResponse FromLinha(LinhaAuditoria l) => new(
        l.Id, l.Acao, CatalogoAuditoria.Rotulo(l.Acao),
        l.UsuarioId is { } id ? new ReferenciaResponse(id, l.UsuarioNome ?? string.Empty) : null,
        l.DispositivoId, l.Hostname, l.Detalhes, l.Ip, l.OcorridoEm);
}

/// <summary>Valores possíveis dos filtros da tela de auditoria.</summary>
public record OpcoesAuditoriaResponse(
    IReadOnlyList<AcaoAuditoria> Acoes,
    IReadOnlyList<string> Grupos,
    IReadOnlyList<ReferenciaResponse> Usuarios,
    IReadOnlyList<DispositivoAuditadoResponse> Dispositivos);

/// <summary>Computador que aparece na auditoria; <see cref="Hostname"/> nulo quando o registro foi apagado.</summary>
public record DispositivoAuditadoResponse(Guid Id, string? Hostname, bool Ativo);
