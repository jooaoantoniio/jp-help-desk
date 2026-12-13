using System.Text.RegularExpressions;
using JpHelpDesk.Api.DTOs.Metricas;
using JpHelpDesk.Api.Exceptions;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Repositories;

namespace JpHelpDesk.Api.Services.Agentes;

public interface IMetricasService
{
    /// <summary>
    /// Guarda as amostras válidas de um lote do agente e descarta as outras. Devolve quantas foram guardadas.
    /// </summary>
    Task<int> RegistrarAsync(Guid dispositivoId, IReadOnlyList<AmostraMetricasAgente?> amostras, CancellationToken cancellationToken);

    /// <summary>Histórico de um período ("1h", "24h", "7d" ou "30d"; padrão "24h") e a amostra mais recente.</summary>
    Task<MetricasResponse> ObterAsync(Guid dispositivoId, string? periodo, CancellationToken cancellationToken);

    /// <summary>Apaga as amostras com mais de <see cref="LimitesMetricas.Retencao"/>. Devolve quantas.</summary>
    Task<int> ApagarVencidasAsync(CancellationToken cancellationToken);
}

/// <summary>Monitoramento contínuo (Fase 5c, ADR-020).</summary>
public partial class MetricasService(
    IMetricaRepository metricas,
    IDispositivoRepository dispositivos,
    TimeProvider timeProvider,
    ILogger<MetricasService> logger) : IMetricasService
{
    public const string PeriodoPadrao = "24h";

    public async Task<int> RegistrarAsync(
        Guid dispositivoId, IReadOnlyList<AmostraMetricasAgente?> amostras, CancellationToken cancellationToken)
    {
        if (amostras.Count > LimitesMetricas.MaximoPorEnvio)
        {
            throw new RegraNegocioException($"Envie no máximo {LimitesMetricas.MaximoPorEnvio} amostras por vez.");
        }

        // Um lote recusado inteiro voltaria do agente para sempre (ele só descarta depois da confirmação). Por isso
        // o lote é aceito e cada amostra inválida é descartada sozinha.
        var agora = timeProvider.GetUtcNow();
        var ultima = await metricas.UltimaColetaAsync(dispositivoId, cancellationToken);
        var novas = new List<AmostraMetrica>();
        var descartadas = 0;

        foreach (var amostra in amostras.OfType<AmostraMetricasAgente>().OrderBy(a => a.ColetadaEm))
        {
            var convertida = Converter(dispositivoId, amostra, agora);
            if (convertida is null || (ultima is not null && convertida.ColetadaEm < ultima.Value + LimitesMetricas.EspacoMinimo))
            {
                descartadas++;
                continue;
            }

            novas.Add(convertida);
            ultima = convertida.ColetadaEm;
        }

        descartadas += amostras.Count(a => a is null);
        if (descartadas > 0)
        {
            // Reenvio de um lote já gravado (a confirmação se perdeu) também cai aqui: não é erro.
            logger.LogInformation("Monitoramento: {Descartadas} de {Total} amostras do dispositivo {DispositivoId} descartadas.",
                descartadas, amostras.Count, dispositivoId);
        }

        if (novas.Count > 0)
        {
            metricas.Adicionar(novas);
            await metricas.SalvarAlteracoesAsync(cancellationToken);
        }

        return novas.Count;
    }

    public async Task<MetricasResponse> ObterAsync(Guid dispositivoId, string? periodo, CancellationToken cancellationToken)
    {
        periodo = string.IsNullOrWhiteSpace(periodo) ? PeriodoPadrao : periodo.Trim().ToLowerInvariant();
        if (!PeriodosMetricas.Todos.TryGetValue(periodo, out var regra))
        {
            throw new RegraNegocioException($"Período inválido. Use {string.Join(", ", PeriodosMetricas.Todos.Keys)}.");
        }

        _ = await dispositivos.ObterPorIdAsync(dispositivoId, cancellationToken)
            ?? throw new RecursoNaoEncontradoException($"Dispositivo {dispositivoId} não encontrado.");

        var fim = timeProvider.GetUtcNow();
        var inicio = AlinharAoPonto(fim - regra.Duracao, regra.MinutosPorPonto);
        var pontos = await metricas.ListarPontosAsync(dispositivoId, inicio, fim, regra.MinutosPorPonto, cancellationToken);
        var ultima = await metricas.UltimaAsync(dispositivoId, cancellationToken);

        return new MetricasResponse(
            periodo,
            inicio,
            fim,
            regra.MinutosPorPonto,
            ultima is null
                ? null
                : new AmostraMetricaResponse(ultima.ColetadaEm, ultima.CpuPercentual, ultima.MemoriaPercentual, ultima.DiscoPercentual, ultima.DiscoUnidade),
            pontos);
    }

    public async Task<int> ApagarVencidasAsync(CancellationToken cancellationToken)
    {
        var apagadas = await metricas.ApagarAnterioresAsync(timeProvider.GetUtcNow() - LimitesMetricas.Retencao, cancellationToken);
        if (apagadas > 0)
        {
            logger.LogInformation("Monitoramento: {Apagadas} amostras com mais de {Dias} dias apagadas.",
                apagadas, LimitesMetricas.Retencao.TotalDays);
        }

        return apagadas;
    }

    /// <summary>
    /// Arredonda para baixo até um múltiplo do tamanho do ponto (contado em UTC): os pontos de 15 min caem em
    /// :00, :15, :30 e :45, e o mesmo ponto não muda de lugar entre uma atualização e outra.
    /// </summary>
    public static DateTimeOffset AlinharAoPonto(DateTimeOffset instante, int minutosPorPonto)
    {
        var minutos = instante.ToUnixTimeSeconds() / 60;
        return DateTimeOffset.FromUnixTimeSeconds(minutos / minutosPorPonto * minutosPorPonto * 60);
    }

    /// <summary>Amostra válida convertida para guardar, ou null se algo está fora das regras.</summary>
    internal static AmostraMetrica? Converter(Guid dispositivoId, AmostraMetricasAgente amostra, DateTimeOffset agora)
    {
        if (amostra.ColetadaEm < agora - LimitesMetricas.IdadeMaxima
            || amostra.ColetadaEm > agora + LimitesMetricas.AdiantamentoMaximo
            || !Percentual(amostra.CpuPercentual)
            || !Percentual(amostra.MemoriaPercentual)
            || amostra.Volumes is { Count: > LimitesMetricas.MaximoVolumes })
        {
            return null;
        }

        // Volume inválido não derruba a amostra: só fica de fora do "mais cheio".
        var maisCheio = (amostra.Volumes ?? [])
            .Where(v => v is not null && UnidadeValida().IsMatch(v.Unidade ?? string.Empty)
                && v.TotalBytes > 0 && v.LivreBytes >= 0 && v.LivreBytes <= v.TotalBytes)
            .Select(v => new { Unidade = v.Unidade.ToUpperInvariant(), Uso = 100.0 * (v.TotalBytes - v.LivreBytes) / v.TotalBytes })
            .OrderByDescending(v => v.Uso)
            .FirstOrDefault();

        return new AmostraMetrica
        {
            DispositivoId = dispositivoId,
            ColetadaEm = amostra.ColetadaEm.ToUniversalTime(),
            CpuPercentual = Math.Round(amostra.CpuPercentual, 1),
            MemoriaPercentual = Math.Round(amostra.MemoriaPercentual, 1),
            DiscoPercentual = maisCheio is null ? null : Math.Round(maisCheio.Uso, 1),
            DiscoUnidade = maisCheio?.Unidade
        };
    }

    private static bool Percentual(double valor) => double.IsFinite(valor) && valor is >= 0 and <= 100;

    [GeneratedRegex("^[A-Za-z]:$")]
    private static partial Regex UnidadeValida();
}

/// <summary>
/// Apaga as amostras vencidas a cada hora (a primeira limpeza, 1 minuto depois de a API subir). Uma falha (banco
/// fora do ar, por exemplo) fica no log e a próxima rodada tenta de novo: nunca derruba a API.
/// </summary>
public sealed class LimpezaMetricas(IServiceScopeFactory escopos, TimeProvider timeProvider, ILogger<LimpezaMetricas> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), timeProvider, stoppingToken);
            using var relogio = new PeriodicTimer(LimitesMetricas.IntervaloLimpeza, timeProvider);
            do
            {
                await LimparAsync(stoppingToken);
            }
            while (await relogio.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task LimparAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var escopo = escopos.CreateAsyncScope();
            await escopo.ServiceProvider.GetRequiredService<IMetricasService>().ApagarVencidasAsync(cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "Monitoramento: a limpeza das amostras vencidas falhou; nova tentativa em 1 hora.");
        }
    }
}
