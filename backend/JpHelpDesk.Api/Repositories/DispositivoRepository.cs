using JpHelpDesk.Api.Data;
using JpHelpDesk.Api.Data.Extensions;
using JpHelpDesk.Api.DTOs.Common;
using JpHelpDesk.Api.DTOs.Dispositivos;
using JpHelpDesk.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace JpHelpDesk.Api.Repositories;

public interface IDispositivoRepository
{
    /// <param name="query">Filtros e paginação.</param>
    /// <param name="idsOnline">Dispositivos conectados agora (usado pelo filtro "Online").</param>
    /// <param name="cancellationToken">Token de cancelamento.</param>
    Task<ResultadoPaginado<Dispositivo>> ListarAsync(DispositivoQuery query, IReadOnlyCollection<Guid> idsOnline, CancellationToken cancellationToken);
    Task<int> ContarAtivosAsync(CancellationToken cancellationToken);
    Task<Dispositivo?> ObterPorIdAsync(Guid id, CancellationToken cancellationToken);
    Task<bool> EstaAtivoAsync(Guid id, CancellationToken cancellationToken);
    Task<bool> ImpressaoDigitalExisteAsync(string impressaoDigital, CancellationToken cancellationToken);

    /// <summary>Atualiza só o momento e o IP do último contato (sem carregar a entidade).</summary>
    Task RegistrarContatoAsync(Guid id, DateTimeOffset quando, string? ip, CancellationToken cancellationToken);
    Task<ResultadoPaginado<LogAgente>> ListarLogsAsync(Guid dispositivoId, PaginacaoQuery paginacao, CancellationToken cancellationToken);
    void Adicionar(Dispositivo dispositivo);
    void AdicionarLogs(IEnumerable<LogAgente> logs);
    Task SalvarAlteracoesAsync(CancellationToken cancellationToken);
}

public class DispositivoRepository(AppDbContext context) : IDispositivoRepository
{
    public async Task<ResultadoPaginado<Dispositivo>> ListarAsync(
        DispositivoQuery query, IReadOnlyCollection<Guid> idsOnline, CancellationToken cancellationToken)
    {
        var consulta = context.Dispositivos.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Busca))
        {
            var busca = query.Busca.Trim();
            consulta = consulta.Where(d => d.Hostname.Contains(busca)
                || (d.Dominio != null && d.Dominio.Contains(busca))
                || d.SistemaOperacional.Contains(busca));
        }

        if (query.Ativo.HasValue)
        {
            consulta = consulta.Where(d => d.Ativo == query.Ativo.Value);
        }

        if (query.Online.HasValue)
        {
            consulta = query.Online.Value
                ? consulta.Where(d => idsOnline.Contains(d.Id))
                : consulta.Where(d => !idsOnline.Contains(d.Id));
        }

        return await consulta
            .OrderBy(d => d.Hostname)
            .ThenBy(d => d.Id)
            .ToResultadoPaginadoAsync(query, cancellationToken);
    }

    public Task<int> ContarAtivosAsync(CancellationToken cancellationToken) =>
        context.Dispositivos.CountAsync(d => d.Ativo, cancellationToken);

    public Task<Dispositivo?> ObterPorIdAsync(Guid id, CancellationToken cancellationToken) =>
        context.Dispositivos.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    public Task<bool> EstaAtivoAsync(Guid id, CancellationToken cancellationToken) =>
        context.Dispositivos.AnyAsync(d => d.Id == id && d.Ativo, cancellationToken);

    public Task<bool> ImpressaoDigitalExisteAsync(string impressaoDigital, CancellationToken cancellationToken) =>
        context.Dispositivos.AnyAsync(d => d.ImpressaoDigitalChave == impressaoDigital, cancellationToken);

    public Task RegistrarContatoAsync(Guid id, DateTimeOffset quando, string? ip, CancellationToken cancellationToken) =>
        context.Dispositivos
            .Where(d => d.Id == id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(d => d.UltimoContatoEm, quando)
                .SetProperty(d => d.UltimoIp, ip), cancellationToken);

    public Task<ResultadoPaginado<LogAgente>> ListarLogsAsync(Guid dispositivoId, PaginacaoQuery paginacao, CancellationToken cancellationToken) =>
        context.LogsAgente.AsNoTracking()
            .Where(l => l.DispositivoId == dispositivoId)
            .OrderByDescending(l => l.RecebidoEm)
            .ThenByDescending(l => l.Id)
            .ToResultadoPaginadoAsync(paginacao, cancellationToken);

    public void Adicionar(Dispositivo dispositivo) => context.Dispositivos.Add(dispositivo);

    public void AdicionarLogs(IEnumerable<LogAgente> logs) => context.LogsAgente.AddRange(logs);

    public Task SalvarAlteracoesAsync(CancellationToken cancellationToken) => context.SaveChangesAsync(cancellationToken);
}
