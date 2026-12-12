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

public class AuditoriaQuery : PaginacaoQuery
{
    public Guid? DispositivoId { get; set; }
}

public record EventoAuditoriaResponse(
    long Id,
    string Acao,
    ReferenciaResponse? Usuario,
    Guid? DispositivoId,
    string Detalhes,
    string? Ip,
    DateTimeOffset OcorridoEm)
{
    public static EventoAuditoriaResponse FromEntity(EventoAuditoria e) => new(
        e.Id, e.Acao, e.Usuario is null ? null : new ReferenciaResponse(e.Usuario.Id, e.Usuario.Nome),
        e.DispositivoId, e.Detalhes, e.Ip, e.OcorridoEm);
}
