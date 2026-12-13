namespace JpHelpDesk.Api.DTOs.Metricas;

/// <summary>Volume fixo numa amostra enviada pelo agente (espelha VolumeMetricaAgente do agente).</summary>
public record VolumeMetricaAgente(string Unidade, long TotalBytes, long LivreBytes);

/// <summary>Amostra enviada pelo agente pelo hub (espelha AmostraMetricasAgente do agente).</summary>
public record AmostraMetricasAgente(
    DateTimeOffset ColetadaEm,
    double CpuPercentual,
    double MemoriaPercentual,
    IReadOnlyList<VolumeMetricaAgente>? Volumes);

/// <summary>Períodos do gráfico e o tamanho de cada ponto.</summary>
public static class PeriodosMetricas
{
    public static readonly IReadOnlyDictionary<string, (TimeSpan Duracao, int MinutosPorPonto)> Todos =
        new Dictionary<string, (TimeSpan, int)>
        {
            ["1h"] = (TimeSpan.FromHours(1), 1),     // 60 pontos: cada amostra
            ["24h"] = (TimeSpan.FromHours(24), 15),  // 96 pontos
            ["7d"] = (TimeSpan.FromDays(7), 60),     // 168 pontos
            ["30d"] = (TimeSpan.FromDays(30), 360)   // 120 pontos
        };
}

/// <summary>Um ponto do gráfico: as amostras de um intervalo resumidas.</summary>
/// <param name="Em">Início do intervalo.</param>
/// <param name="Amostras">Quantas amostras entraram no ponto.</param>
/// <param name="CpuMedia">CPU média das amostras do ponto.</param>
/// <param name="CpuMaxima">Maior CPU entre as amostras do ponto (o pico).</param>
/// <param name="MemoriaMedia">Memória média das amostras do ponto.</param>
/// <param name="MemoriaMaxima">Maior uso de memória entre as amostras do ponto.</param>
/// <param name="DiscoMaximo">Maior uso de disco no ponto (null se nenhuma amostra informou volumes).</param>
public record PontoMetrica(
    DateTimeOffset Em,
    int Amostras,
    double CpuMedia,
    double CpuMaxima,
    double MemoriaMedia,
    double MemoriaMaxima,
    double? DiscoMaximo);

public record AmostraMetricaResponse(
    DateTimeOffset ColetadaEm,
    double CpuPercentual,
    double MemoriaPercentual,
    double? DiscoPercentual,
    string? DiscoUnidade);

/// <summary>Histórico de um período. Intervalos sem amostra (computador desligado ou offline) não viram ponto.</summary>
public record MetricasResponse(
    string Periodo,
    DateTimeOffset Inicio,
    DateTimeOffset Fim,
    int MinutosPorPonto,
    AmostraMetricaResponse? Ultima,
    IReadOnlyList<PontoMetrica> Pontos);
