using JpHelpDesk.Api.Models.Enums;

namespace JpHelpDesk.Api.Models;

/// <summary>
/// Regra global de um tipo de alerta (Fase 5d — ADR-020): vale para todos os computadores. Só o ADMIN altera.
/// </summary>
public class RegraAlerta
{
    /// <summary>Uma regra por tipo: o tipo é a chave.</summary>
    public TipoAlerta Tipo { get; set; }

    public bool Ativa { get; set; } = true;

    /// <summary>Percentual que dispara (CPU, memória e disco); nulo para offline e serviço.</summary>
    public int? LimitePercentual { get; set; }

    /// <summary>
    /// Por quanto tempo a situação precisa durar para disparar (e, nos recursos, para normalizar).
    /// </summary>
    public int DuracaoMinutos { get; set; }

    public DateTimeOffset? AtualizadaEm { get; set; }
    public int? AtualizadaPorId { get; set; }
    public Usuario? AtualizadaPor { get; set; }

    /// <summary>Tipos medidos em percentual (têm limite).</summary>
    public static bool TemLimite(TipoAlerta tipo) => tipo is TipoAlerta.Cpu or TipoAlerta.Memoria or TipoAlerta.Disco;
}
