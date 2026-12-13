using JpHelpDesk.Api.Data;
using JpHelpDesk.Api.DTOs.Metricas;
using JpHelpDesk.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace JpHelpDesk.Api.Repositories;

public interface IMetricaRepository
{
    Task<DateTimeOffset?> UltimaColetaAsync(Guid dispositivoId, CancellationToken cancellationToken);
    Task<AmostraMetrica?> UltimaAsync(Guid dispositivoId, CancellationToken cancellationToken);

    /// <summary>
    /// Resume as amostras de [inicio, fim] em pontos de <paramref name="minutosPorPonto"/> minutos, no banco (o
    /// período de 30 dias tem até 43.200 amostras; só os 120 pontos saem do SQL Server).
    /// </summary>
    Task<IReadOnlyList<PontoMetrica>> ListarPontosAsync(
        Guid dispositivoId, DateTimeOffset inicio, DateTimeOffset fim, int minutosPorPonto, CancellationToken cancellationToken);

    void Adicionar(IEnumerable<AmostraMetrica> amostras);
    Task SalvarAlteracoesAsync(CancellationToken cancellationToken);

    /// <summary>Apaga as amostras anteriores a <paramref name="limite"/> (de todos os dispositivos). Devolve quantas.</summary>
    Task<int> ApagarAnterioresAsync(DateTimeOffset limite, CancellationToken cancellationToken);
}

public class MetricaRepository(AppDbContext context) : IMetricaRepository
{
    public async Task<DateTimeOffset?> UltimaColetaAsync(Guid dispositivoId, CancellationToken cancellationToken) =>
        await context.AmostrasMetricas
            .Where(a => a.DispositivoId == dispositivoId)
            .MaxAsync(a => (DateTimeOffset?)a.ColetadaEm, cancellationToken);

    public Task<AmostraMetrica?> UltimaAsync(Guid dispositivoId, CancellationToken cancellationToken) =>
        context.AmostrasMetricas.AsNoTracking()
            .Where(a => a.DispositivoId == dispositivoId)
            .OrderByDescending(a => a.ColetadaEm)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<PontoMetrica>> ListarPontosAsync(
        Guid dispositivoId, DateTimeOffset inicio, DateTimeOffset fim, int minutosPorPonto, CancellationToken cancellationToken)
    {
        // DATEDIFF(minute, inicio, ColetadaEm) / minutosPorPonto: divisão inteira no SQL = índice do ponto.
        var grupos = await context.AmostrasMetricas.AsNoTracking()
            .Where(a => a.DispositivoId == dispositivoId && a.ColetadaEm >= inicio && a.ColetadaEm < fim)
            .GroupBy(a => EF.Functions.DateDiffMinute(inicio, a.ColetadaEm) / minutosPorPonto)
            .Select(g => new
            {
                Indice = g.Key,
                Amostras = g.Count(),
                CpuMedia = g.Average(a => a.CpuPercentual),
                CpuMaxima = g.Max(a => a.CpuPercentual),
                MemoriaMedia = g.Average(a => a.MemoriaPercentual),
                MemoriaMaxima = g.Max(a => a.MemoriaPercentual),
                DiscoMaximo = g.Max(a => a.DiscoPercentual)
            })
            .OrderBy(p => p.Indice)
            .ToListAsync(cancellationToken);

        return grupos
            .Select(p => new PontoMetrica(
                inicio.AddMinutes((double)p.Indice * minutosPorPonto),
                p.Amostras,
                Math.Round(p.CpuMedia, 1),
                p.CpuMaxima,
                Math.Round(p.MemoriaMedia, 1),
                p.MemoriaMaxima,
                p.DiscoMaximo))
            .ToList();
    }

    public void Adicionar(IEnumerable<AmostraMetrica> amostras) => context.AmostrasMetricas.AddRange(amostras);

    public Task SalvarAlteracoesAsync(CancellationToken cancellationToken) => context.SaveChangesAsync(cancellationToken);

    public Task<int> ApagarAnterioresAsync(DateTimeOffset limite, CancellationToken cancellationToken) =>
        context.AmostrasMetricas.Where(a => a.ColetadaEm < limite).ExecuteDeleteAsync(cancellationToken);
}
