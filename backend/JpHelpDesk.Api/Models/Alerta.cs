using JpHelpDesk.Api.Models.Enums;

namespace JpHelpDesk.Api.Models;

/// <summary>
/// Alerta de um computador (Fase 5d — ADR-020). Aberto, aparece no painel e tem um chamado ligado; quando a situação
/// normaliza é resolvido sozinho e isso entra no histórico do chamado. Há no máximo um alerta aberto por
/// dispositivo, tipo e chave (índice único filtrado).
/// </summary>
public class Alerta
{
    public long Id { get; set; }

    public Guid DispositivoId { get; set; }
    public Dispositivo Dispositivo { get; set; } = null!;

    public TipoAlerta Tipo { get; set; }

    /// <summary>Distingue alertas do mesmo tipo: o nome do serviço; vazio nos outros tipos.</summary>
    public string Chave { get; set; } = string.Empty;

    /// <summary>O que disparou, em texto (ex.: "CPU acima de 90% por 10 minutos (pico de 98,5%).").</summary>
    public string Descricao { get; set; } = string.Empty;

    public DateTimeOffset AbertoEm { get; set; }
    public DateTimeOffset? ResolvidoEm { get; set; }

    /// <summary>Por que foi resolvido (ex.: "O computador voltou a ficar online.").</summary>
    public string? Resolucao { get; set; }

    public int? ChamadoId { get; set; }
    public Chamado? Chamado { get; set; }
}
