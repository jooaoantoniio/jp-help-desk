using JpHelpDesk.Api.Data;
using JpHelpDesk.Api.Data.Extensions;
using JpHelpDesk.Api.DTOs.Common;
using JpHelpDesk.Api.DTOs.Dispositivos;
using JpHelpDesk.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace JpHelpDesk.Api.Repositories;

public interface IAuditoriaRepository
{
    Task<ResultadoPaginado<EventoAuditoria>> ListarAsync(AuditoriaQuery query, CancellationToken cancellationToken);

    /// <summary>Grava o evento imediatamente (independe do SaveChanges de outras operações).</summary>
    Task RegistrarAsync(EventoAuditoria evento, CancellationToken cancellationToken);
}

public class AuditoriaRepository(AppDbContext context) : IAuditoriaRepository
{
    public Task<ResultadoPaginado<EventoAuditoria>> ListarAsync(AuditoriaQuery query, CancellationToken cancellationToken)
    {
        var consulta = context.EventosAuditoria.AsNoTracking().Include(e => e.Usuario).AsQueryable();

        if (query.DispositivoId.HasValue)
        {
            consulta = consulta.Where(e => e.DispositivoId == query.DispositivoId.Value);
        }

        return consulta
            .OrderByDescending(e => e.OcorridoEm)
            .ThenByDescending(e => e.Id)
            .ToResultadoPaginadoAsync(query, cancellationToken);
    }

    public async Task RegistrarAsync(EventoAuditoria evento, CancellationToken cancellationToken)
    {
        context.EventosAuditoria.Add(evento);
        await context.SaveChangesAsync(cancellationToken);
    }
}
