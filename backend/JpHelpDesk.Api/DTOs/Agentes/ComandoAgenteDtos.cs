using System.ComponentModel.DataAnnotations;
using JpHelpDesk.Api.Models;

namespace JpHelpDesk.Api.DTOs.Agentes;

/// <summary>
/// Mensagem "ExecutarComando" do servidor para o agente. Espelha HelpDesk.Agent.Core.Contratos.ComandoRemotoAgente.
/// Os textos de Shell são "POWERSHELL" ou "CMD".
/// </summary>
public record ComandoParaAgente(Guid ComandoId, string Shell, string Comando, int TimeoutSegundos);

/// <summary>Trecho de saída enviado pelo agente durante a execução.</summary>
public class SaidaComandoAgente
{
    [Required]
    public Guid? ComandoId { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Sequência inválida.")]
    public int Sequencia { get; set; }

    /// <summary>"SAIDA" (stdout) ou "ERRO" (stderr).</summary>
    [Required(ErrorMessage = "O fluxo é obrigatório.")]
    [StringLength(10)]
    public string Fluxo { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = true)]
    [StringLength(LimitesComando.MaximoCaracteresPorTrecho, ErrorMessage = "Trecho de saída grande demais.")]
    public string Texto { get; set; } = string.Empty;
}

/// <summary>Fim da execução, informado pelo agente.</summary>
public class FinalizacaoComandoAgente
{
    [Required]
    public Guid? ComandoId { get; set; }

    /// <summary>CONCLUIDO, FALHOU, TEMPO_ESGOTADO, CANCELADO ou RECUSADO.</summary>
    [Required(ErrorMessage = "O status é obrigatório.")]
    [StringLength(20)]
    public string Status { get; set; } = string.Empty;

    public int? CodigoSaida { get; set; }

    /// <summary>O agente descartou parte da saída (passou do limite).</summary>
    public bool SaidaTruncada { get; set; }

    [StringLength(500)]
    public string? Mensagem { get; set; }
}
