using JpHelpDesk.Api.Data;
using JpHelpDesk.Api.Data.Extensions;
using JpHelpDesk.Api.DTOs.Common;
using JpHelpDesk.Api.DTOs.Dispositivos;
using JpHelpDesk.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace JpHelpDesk.Api.Repositories;

public interface IAuditoriaRepository
{
    Task<ResultadoPaginado<LinhaAuditoria>> ListarAsync(AuditoriaQuery query, CancellationToken cancellationToken);

    /// <summary>Os <paramref name="maximo"/> eventos mais recentes do filtro e o total que o filtro encontrou.</summary>
    Task<(int Total, List<LinhaAuditoria> Linhas)> ListarParaExportarAsync(AuditoriaQuery query, int maximo, CancellationToken cancellationToken);

    /// <summary>Pessoas que aparecem na auditoria (inclusive inativas, que continuam respondendo pelo que fizeram).</summary>
    Task<List<ReferenciaResponse>> ListarUsuariosAuditadosAsync(CancellationToken cancellationToken);

    /// <summary>Computadores que aparecem na auditoria, inclusive revogados e apagados.</summary>
    Task<List<DispositivoAuditadoResponse>> ListarDispositivosAuditadosAsync(CancellationToken cancellationToken);

    /// <summary>Grava o evento imediatamente (independe do SaveChanges de outras operações).</summary>
    Task RegistrarAsync(EventoAuditoria evento, CancellationToken cancellationToken);
}

public class AuditoriaRepository(AppDbContext context) : IAuditoriaRepository
{
    public Task<ResultadoPaginado<LinhaAuditoria>> ListarAsync(AuditoriaQuery query, CancellationToken cancellationToken) =>
        Linhas(Filtrar(query)).ToResultadoPaginadoAsync(query, cancellationToken);

    public async Task<(int Total, List<LinhaAuditoria> Linhas)> ListarParaExportarAsync(
        AuditoriaQuery query, int maximo, CancellationToken cancellationToken)
    {
        var filtrados = Filtrar(query);
        var total = await filtrados.CountAsync(cancellationToken);
        var linhas = await Linhas(filtrados).Take(maximo).ToListAsync(cancellationToken);
        return (total, linhas);
    }

    public Task<List<ReferenciaResponse>> ListarUsuariosAuditadosAsync(CancellationToken cancellationToken) =>
        context.Usuarios.AsNoTracking()
            .Where(u => context.EventosAuditoria.Any(e => e.UsuarioId == u.Id))
            .OrderBy(u => u.Nome)
            .Select(u => new ReferenciaResponse(u.Id, u.Nome))
            .ToListAsync(cancellationToken);

    public async Task<List<DispositivoAuditadoResponse>> ListarDispositivosAuditadosAsync(CancellationToken cancellationToken)
    {
        var ids = context.EventosAuditoria.Where(e => e.DispositivoId != null).Select(e => e.DispositivoId!.Value).Distinct();

        var lista = await (
            from id in ids
            join d in context.Dispositivos on id equals d.Id into dj
            from d in dj.DefaultIfEmpty()
            select new DispositivoAuditadoResponse(id, d == null ? null : d.Hostname, d != null && d.Ativo)
        ).ToListAsync(cancellationToken);

        // Ativos primeiro, depois por nome; os apagados (sem nome) no fim.
        return lista
            .OrderByDescending(d => d.Ativo)
            .ThenBy(d => d.Hostname is null)
            .ThenBy(d => d.Hostname, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Id)
            .ToList();
    }

    public async Task RegistrarAsync(EventoAuditoria evento, CancellationToken cancellationToken)
    {
        context.EventosAuditoria.Add(evento);
        await context.SaveChangesAsync(cancellationToken);
    }

    private IQueryable<EventoAuditoria> Filtrar(AuditoriaQuery query)
    {
        var consulta = context.EventosAuditoria.AsNoTracking();

        if (query.DispositivoId.HasValue)
        {
            consulta = consulta.Where(e => e.DispositivoId == query.DispositivoId.Value);
        }

        if (query.UsuarioId.HasValue)
        {
            consulta = consulta.Where(e => e.UsuarioId == query.UsuarioId.Value);
        }
        else if (query.SemUsuario)
        {
            consulta = consulta.Where(e => e.UsuarioId == null);
        }

        if (!string.IsNullOrEmpty(query.Acao))
        {
            consulta = consulta.Where(e => e.Acao == query.Acao);
        }

        if (!string.IsNullOrEmpty(query.Grupo))
        {
            var codigos = CatalogoAuditoria.CodigosDoGrupo(query.Grupo);
            consulta = consulta.Where(e => codigos.Contains(e.Acao));
        }

        if (query.De.HasValue)
        {
            consulta = consulta.Where(e => e.OcorridoEm >= query.De.Value);
        }

        if (query.Ate.HasValue)
        {
            consulta = consulta.Where(e => e.OcorridoEm <= query.Ate.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Texto))
        {
            // Contains vira LIKE com escape de % e _: o texto digitado é procurado literalmente.
            var texto = query.Texto.Trim();
            consulta = consulta.Where(e => e.Detalhes.Contains(texto));
        }

        return consulta;
    }

    /// <summary>Mais recentes primeiro, já com o nome de quem fez e do computador.</summary>
    private IQueryable<LinhaAuditoria> Linhas(IQueryable<EventoAuditoria> eventos) =>
        from e in eventos
        join d in context.Dispositivos on e.DispositivoId equals (Guid?)d.Id into dj
        from d in dj.DefaultIfEmpty()
        orderby e.OcorridoEm descending, e.Id descending
        select new LinhaAuditoria(
            e.Id, e.Acao, e.UsuarioId, e.Usuario == null ? null : e.Usuario.Nome,
            e.DispositivoId, d == null ? null : d.Hostname, e.Detalhes, e.Ip, e.OcorridoEm);
}
