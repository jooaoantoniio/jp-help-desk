namespace HelpDesk.Agent.Core.Contratos;

/// <summary>Uso de um volume fixo (disco local) no momento da amostra.</summary>
/// <param name="Unidade">Letra da unidade, como "C:".</param>
public sealed record VolumeMetricaAgente(string Unidade, long TotalBytes, long LivreBytes);

/// <summary>
/// Uma amostra do monitoramento contínuo (Fase 5c, ADR-020): CPU média do último minuto, memória em uso e os
/// volumes fixos. Coletada a cada minuto, mesmo offline; enviada em lotes pelo hub quando há conexão.
/// </summary>
public sealed record AmostraMetricasAgente(
    DateTimeOffset ColetadaEm,
    double CpuPercentual,
    double MemoriaPercentual,
    IReadOnlyList<VolumeMetricaAgente> Volumes);

public static class LimitesMetricas
{
    /// <summary>Uma amostra por minuto.</summary>
    public static readonly TimeSpan Intervalo = TimeSpan.FromMinutes(1);

    /// <summary>Amostras guardadas na memória do agente enquanto offline (1 hora; as mais antigas são descartadas).</summary>
    public const int CapacidadeFila = 60;

    /// <summary>Amostras por chamada ao hub.</summary>
    public const int MaximoPorEnvio = 60;

    /// <summary>Volumes por amostra (letras de A a Z).</summary>
    public const int MaximoVolumes = 26;
}
