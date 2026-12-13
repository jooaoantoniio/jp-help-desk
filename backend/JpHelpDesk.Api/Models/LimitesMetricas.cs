namespace JpHelpDesk.Api.Models;

/// <summary>Regras do monitoramento contínuo (Fase 5c, ADR-020). Espelham LimitesMetricas do agente.</summary>
public static class LimitesMetricas
{
    /// <summary>Amostras por chamada do agente (1 hora guardada enquanto offline).</summary>
    public const int MaximoPorEnvio = 60;

    public const int MaximoVolumes = 26;

    /// <summary>Quanto tempo as amostras ficam no banco.</summary>
    public static readonly TimeSpan Retencao = TimeSpan.FromDays(30);

    /// <summary>
    /// Amostra mais velha aceita: a fila do agente guarda 1 hora; a folga cobre relógios um pouco atrasados.
    /// </summary>
    public static readonly TimeSpan IdadeMaxima = TimeSpan.FromHours(2);

    /// <summary>Relógio do agente adiantado além disso: a amostra é descartada.</summary>
    public static readonly TimeSpan AdiantamentoMaximo = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Espaço mínimo entre duas amostras guardadas. O agente manda uma por minuto; isto impede que um agente com
    /// defeito (ou adulterado) encha o banco mandando milhares de amostras com horários colados.
    /// </summary>
    public static readonly TimeSpan EspacoMinimo = TimeSpan.FromSeconds(30);

    /// <summary>Intervalo da limpeza das amostras vencidas.</summary>
    public static readonly TimeSpan IntervaloLimpeza = TimeSpan.FromHours(1);
}
