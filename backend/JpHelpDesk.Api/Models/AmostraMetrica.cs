namespace JpHelpDesk.Api.Models;

/// <summary>
/// Uma amostra do monitoramento contínuo (Fase 5c, ADR-020): uma por minuto por dispositivo, guardada por
/// <see cref="LimitesMetricas.Retencao"/>. Do disco fica só o volume mais cheio, que é o que importa para o
/// gráfico e para os alertas (5d).
/// </summary>
public class AmostraMetrica
{
    public long Id { get; set; }

    public Guid DispositivoId { get; set; }
    public Dispositivo Dispositivo { get; set; } = null!;

    /// <summary>Momento da amostra no relógio do agente (conferido contra o relógio do servidor ao receber).</summary>
    public DateTimeOffset ColetadaEm { get; set; }

    /// <summary>CPU média do minuto, de 0 a 100.</summary>
    public double CpuPercentual { get; set; }

    /// <summary>Memória física em uso, de 0 a 100.</summary>
    public double MemoriaPercentual { get; set; }

    /// <summary>Uso do volume fixo mais cheio, de 0 a 100 (null se o agente não informou volumes).</summary>
    public double? DiscoPercentual { get; set; }

    /// <summary>Letra do volume mais cheio, como "C:".</summary>
    public string? DiscoUnidade { get; set; }
}
