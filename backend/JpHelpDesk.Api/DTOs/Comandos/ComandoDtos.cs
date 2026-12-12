using System.ComponentModel.DataAnnotations;
using JpHelpDesk.Api.DTOs.Common;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Models.Enums;

namespace JpHelpDesk.Api.DTOs.Comandos;

/// <summary>Pedido de execução de um comando no terminal remoto.</summary>
public class ExecutarComandoRequest
{
    /// <summary>POWERSHELL ou CMD.</summary>
    /// <example>POWERSHELL</example>
    [Required(ErrorMessage = "Escolha o interpretador (POWERSHELL ou CMD).")]
    public ShellComando? Shell { get; set; }

    /// <example>Get-Service Spooler</example>
    [Required(ErrorMessage = "O comando é obrigatório.")]
    [TamanhoTexto(LimitesComando.MaximoCaracteresComando, ErrorMessage = "O comando deve ter no máximo 8000 caracteres.")]
    public string Comando { get; set; } = string.Empty;

    /// <summary>Por que o comando está sendo executado (fica registrado junto com o comando).</summary>
    /// <example>Chamado #123: impressora parada</example>
    [Required(ErrorMessage = "O motivo é obrigatório.")]
    [TamanhoTexto(LimitesComando.MaximoCaracteresMotivo, MinimumLength = LimitesComando.MinimoCaracteresMotivo,
        ErrorMessage = "O motivo deve ter entre 5 e 500 caracteres.")]
    public string Motivo { get; set; } = string.Empty;

    /// <summary>Tempo máximo de execução, em segundos (5 a 600; padrão 60).</summary>
    /// <example>60</example>
    [Range(LimitesComando.TimeoutMinimoSegundos, LimitesComando.TimeoutMaximoSegundos,
        ErrorMessage = "O tempo limite deve estar entre 5 e 600 segundos.")]
    public int? TimeoutSegundos { get; set; }
}

/// <summary>Comando do terminal remoto (sem a saída).</summary>
public record ComandoResumoResponse(
    Guid Id,
    Guid DispositivoId,
    ShellComando Shell,
    string Comando,
    string Motivo,
    int TimeoutSegundos,
    StatusComando Status,
    int? CodigoSaida,
    string? Mensagem,
    bool SaidaTruncada,
    ReferenciaResponse Usuario,
    ReferenciaResponse? CanceladoPor,
    DateTimeOffset SolicitadoEm,
    DateTimeOffset? IniciadoEm,
    DateTimeOffset? FinalizadoEm)
{
    public static ComandoResumoResponse FromEntity(ComandoRemoto c) => new(
        c.Id, c.DispositivoId, c.Shell, c.Comando, c.Motivo, c.TimeoutSegundos, c.Status, c.CodigoSaida, c.Mensagem,
        c.SaidaTruncada, new ReferenciaResponse(c.Usuario.Id, c.Usuario.Nome),
        c.CanceladoPor is null ? null : new ReferenciaResponse(c.CanceladoPor.Id, c.CanceladoPor.Nome),
        c.SolicitadoEm, c.IniciadoEm, c.FinalizadoEm);
}

/// <summary>Trecho de saída.</summary>
public record SaidaComandoResponse(int Sequencia, FluxoSaida Fluxo, string Texto);

/// <summary>
/// Comando com a saída a partir de <c>aPartirDe</c> (leitura incremental enquanto ele roda: a tela pede só o que
/// chegou depois do último trecho que já tem).
/// </summary>
public record ComandoResponse(ComandoResumoResponse Comando, IReadOnlyList<SaidaComandoResponse> Saidas);

/// <summary>Filtro de saída na consulta de um comando.</summary>
public class SaidaQuery
{
    /// <summary>Devolve só trechos com sequência maior ou igual a este valor (0 = desde o começo).</summary>
    [Range(0, int.MaxValue, ErrorMessage = "aPartirDe deve ser maior ou igual a 0.")]
    public int APartirDe { get; set; }
}

/// <summary>Liga ou desliga a permissão "Terminal remoto" de um usuário.</summary>
public class PermissaoTerminalRequest
{
    [Required(ErrorMessage = "Informe se o terminal remoto está permitido.")]
    public bool? Permitido { get; set; }
}

/// <summary>Liga ou desliga a permissão "Acesso não assistido" de um ADMIN ou TECNICO.</summary>
public class PermissaoAcessoNaoAssistidoRequest
{
    [Required(ErrorMessage = "Informe se o acesso não assistido está permitido.")]
    public bool? Permitido { get; set; }
}

/// <summary>Liga ou desliga a permissão "Transferência de arquivos" de um ADMIN ou TECNICO.</summary>
public class PermissaoTransferenciaRequest
{
    [Required(ErrorMessage = "Informe se a transferência de arquivos está permitida.")]
    public bool? Permitido { get; set; }
}

/// <summary>Liga ou desliga a permissão "Gerenciamento remoto" (processos e serviços) de um ADMIN ou TECNICO.</summary>
public class PermissaoGerenciamentoRequest
{
    [Required(ErrorMessage = "Informe se o gerenciamento remoto está permitido.")]
    public bool? Permitido { get; set; }
}
