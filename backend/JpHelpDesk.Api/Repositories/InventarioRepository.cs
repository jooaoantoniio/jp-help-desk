using JpHelpDesk.Api.Data;
using JpHelpDesk.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace JpHelpDesk.Api.Repositories;

public interface IInventarioRepository
{
    /// <summary>Inventário com todas as listas (owned types vêm junto automaticamente).</summary>
    Task<InventarioDispositivo?> ObterAsync(Guid dispositivoId, bool rastrear, CancellationToken cancellationToken);
    void Adicionar(InventarioDispositivo inventario);
    Task SalvarAlteracoesAsync(CancellationToken cancellationToken);
}

public class InventarioRepository(AppDbContext context) : IInventarioRepository
{
    public Task<InventarioDispositivo?> ObterAsync(Guid dispositivoId, bool rastrear, CancellationToken cancellationToken)
    {
        var consulta = rastrear ? context.InventariosDispositivo : context.InventariosDispositivo.AsNoTracking();
        // Uma consulta por lista em vez de um JOIN de tudo (evita a "explosão cartesiana": 3000 programas
        // x 5 volumes x 3 placas de rede viraria dezenas de milhares de linhas).
        return consulta.AsSplitQuery().FirstOrDefaultAsync(i => i.DispositivoId == dispositivoId, cancellationToken);
    }

    public void Adicionar(InventarioDispositivo inventario) => context.InventariosDispositivo.Add(inventario);

    public Task SalvarAlteracoesAsync(CancellationToken cancellationToken) => context.SaveChangesAsync(cancellationToken);
}
