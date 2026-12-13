using System.ComponentModel.DataAnnotations;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Models.Enums;

namespace JpHelpDesk.Api.DTOs.Alertas;

/// <summary>Regra global de um tipo de alerta.</summary>
/// <param name="Tipo">OFFLINE, CPU, MEMORIA, DISCO ou SERVICO.</param>
/// <param name="Ativa">false = o tipo não dispara (e os alertas abertos dele são resolvidos).</param>
/// <param name="LimitePercentual">Percentual que dispara (CPU, MEMORIA e DISCO); nulo nos outros.</param>
/// <param name="DuracaoMinutos">Por quanto tempo a situação precisa durar.</param>
/// <param name="DuracaoMinimaMinutos">Menor duração aceita para este tipo.</param>
/// <param name="DuracaoMaximaMinutos">Maior duração aceita para este tipo.</param>
/// <param name="AtualizadaEm">Última alteração (nulo = valores padrão).</param>
/// <param name="AtualizadaPor">Quem alterou por último.</param>
public record RegraAlertaResponse(
    TipoAlerta Tipo,
    bool Ativa,
    int? LimitePercentual,
    int DuracaoMinutos,
    int DuracaoMinimaMinutos,
    int DuracaoMaximaMinutos,
    DateTimeOffset? AtualizadaEm,
    string? AtualizadaPor)
{
    public static RegraAlertaResponse FromEntity(RegraAlerta regra)
    {
        var (minima, maxima) = FaixaDuracao(regra.Tipo);
        return new(regra.Tipo, regra.Ativa, regra.LimitePercentual, regra.DuracaoMinutos, minima, maxima, regra.AtualizadaEm,
            regra.AtualizadaPor?.Nome);
    }

    /// <summary>Durações aceitas por tipo.</summary>
    public static (int Minima, int Maxima) FaixaDuracao(TipoAlerta tipo) => tipo switch
    {
        TipoAlerta.Offline => (LimitesAlertas.DuracaoMinimaOfflineMinutos, LimitesAlertas.DuracaoMaximaOfflineMinutos),
        TipoAlerta.Servico => (LimitesAlertas.DuracaoMinimaMinutos, LimitesAlertas.DuracaoMaximaServicoMinutos),
        _ => (LimitesAlertas.DuracaoMinimaMinutos, LimitesAlertas.DuracaoMaximaRecursosMinutos)
    };
}

/// <summary>Alterar uma regra (PUT /api/alertas/regras/{tipo}). Só ADMIN.</summary>
public class AtualizarRegraAlertaRequest
{
    /// <example>true</example>
    [Required(ErrorMessage = "Informe se a regra está ativa.")]
    public bool? Ativa { get; set; }

    /// <summary>Obrigatório em CPU, MEMORIA e DISCO (50 a 99); ignorado nos outros tipos.</summary>
    /// <example>90</example>
    public int? LimitePercentual { get; set; }

    /// <summary>Offline: 2 a 1440. CPU, MEMORIA e DISCO: 1 a 60. SERVICO: 1 a 60.</summary>
    /// <example>10</example>
    [Required(ErrorMessage = "A duração é obrigatória.")]
    public int? DuracaoMinutos { get; set; }
}

/// <summary>Alerta de um computador.</summary>
/// <param name="Id">Identificador.</param>
/// <param name="DispositivoId">Computador.</param>
/// <param name="Hostname">Nome do computador.</param>
/// <param name="Tipo">OFFLINE, CPU, MEMORIA, DISCO ou SERVICO.</param>
/// <param name="Servico">Nome do serviço (alertas SERVICO).</param>
/// <param name="Descricao">O que disparou.</param>
/// <param name="AbertoEm">Quando disparou.</param>
/// <param name="ResolvidoEm">Quando normalizou (nulo = aberto).</param>
/// <param name="Resolucao">Por que foi resolvido.</param>
/// <param name="ChamadoId">Chamado aberto pelo alerta.</param>
/// <param name="StatusChamado">Status atual desse chamado.</param>
public record AlertaResponse(
    long Id,
    Guid DispositivoId,
    string Hostname,
    TipoAlerta Tipo,
    string? Servico,
    string Descricao,
    DateTimeOffset AbertoEm,
    DateTimeOffset? ResolvidoEm,
    string? Resolucao,
    int? ChamadoId,
    StatusChamado? StatusChamado)
{
    /// <summary>Requer Dispositivo e Chamado carregados.</summary>
    public static AlertaResponse FromEntity(Alerta alerta) => new(
        alerta.Id,
        alerta.DispositivoId,
        alerta.Dispositivo.Hostname,
        alerta.Tipo,
        alerta.Chave.Length == 0 ? null : alerta.Chave,
        alerta.Descricao,
        alerta.AbertoEm,
        alerta.ResolvidoEm,
        alerta.Resolucao,
        alerta.ChamadoId,
        alerta.Chamado?.Status);
}

/// <summary>Painel de alertas: todos os abertos e os resolvidos mais recentes.</summary>
public record AlertasResponse(IReadOnlyList<AlertaResponse> Abertos, IReadOnlyList<AlertaResponse> Resolvidos);

/// <summary>Serviço monitorado num computador.</summary>
/// <param name="Id">Identificador.</param>
/// <param name="Nome">Nome interno (ex.: Spooler).</param>
/// <param name="NomeExibicao">Nome mostrado no Windows.</param>
/// <param name="CriadoEm">Quando passou a ser monitorado.</param>
/// <param name="CriadoPor">Quem escolheu monitorar.</param>
/// <param name="UltimoEstado">Último estado lido (EM_EXECUCAO, PARADO, NAO_ENCONTRADO...).</param>
/// <param name="VerificadoEm">Quando foi lido pela última vez.</param>
/// <param name="ParadoDesde">Desde quando está fora de execução.</param>
public record ServicoMonitoradoResponse(
    int Id,
    string Nome,
    string NomeExibicao,
    DateTimeOffset CriadoEm,
    string CriadoPor,
    string? UltimoEstado,
    DateTimeOffset? VerificadoEm,
    DateTimeOffset? ParadoDesde)
{
    /// <summary>Requer CriadoPor carregado.</summary>
    public static ServicoMonitoradoResponse FromEntity(ServicoMonitorado servico) => new(
        servico.Id,
        servico.Nome,
        servico.NomeExibicao,
        servico.CriadoEm,
        servico.CriadoPor.Nome,
        servico.UltimoEstado,
        servico.VerificadoEm,
        servico.ParadoDesde);
}

/// <summary>Passar a monitorar um serviço (POST /api/dispositivos/{id}/servicos-monitorados).</summary>
public class MonitorarServicoRequest
{
    /// <example>Spooler</example>
    [Required(ErrorMessage = "O nome do serviço é obrigatório.")]
    [StringLength(LimitesGerenciamento.MaximoCaracteresNome, ErrorMessage = "O nome do serviço deve ter no máximo 256 caracteres.")]
    public string Nome { get; set; } = string.Empty;

    /// <summary>Nome mostrado no Windows (da lista de serviços). Se vazio, usa o nome interno.</summary>
    /// <example>Spooler de Impressão</example>
    [StringLength(LimitesGerenciamento.MaximoCaracteresNome, ErrorMessage = "O nome de exibição deve ter no máximo 256 caracteres.")]
    public string? NomeExibicao { get; set; }
}
