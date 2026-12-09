using JpHelpDesk.Api.Data;
using JpHelpDesk.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace JpHelpDesk.Api.Repositories;

public interface ITokenRegistroRepository
{
    Task<IReadOnlyList<TokenRegistroAgente>> ListarAsync(CancellationToken cancellationToken);
    Task<TokenRegistroAgente?> ObterPorIdAsync(int id, CancellationToken cancellationToken);
    Task<TokenRegistroAgente?> ObterPorHashAsync(string hash, CancellationToken cancellationToken);

    /// <summary>
    /// Consome um uso do token de forma atômica (um único UPDATE condicional no banco), para que
    /// registros simultâneos não ultrapassem o limite de usos. Devolve false se o token não vale mais.
    /// </summary>
    Task<bool> ConsumirUsoAsync(int id, DateTimeOffset agora, CancellationToken cancellationToken);
    void Adicionar(TokenRegistroAgente token);
    Task SalvarAlteracoesAsync(CancellationToken cancellationToken);
}

public class TokenRegistroRepository(AppDbContext context) : ITokenRegistroRepository
{
    public async Task<IReadOnlyList<TokenRegistroAgente>> ListarAsync(CancellationToken cancellationToken) =>
        await context.TokensRegistroAgente.AsNoTracking()
            .Include(t => t.CriadoPor)
            .OrderByDescending(t => t.CriadoEm)
            .Take(100)
            .ToListAsync(cancellationToken);

    public Task<TokenRegistroAgente?> ObterPorIdAsync(int id, CancellationToken cancellationToken) =>
        context.TokensRegistroAgente.Include(t => t.CriadoPor).FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

    public Task<TokenRegistroAgente?> ObterPorHashAsync(string hash, CancellationToken cancellationToken) =>
        context.TokensRegistroAgente.AsNoTracking().FirstOrDefaultAsync(t => t.HashToken == hash, cancellationToken);

    public async Task<bool> ConsumirUsoAsync(int id, DateTimeOffset agora, CancellationToken cancellationToken) =>
        await context.TokensRegistroAgente
            .Where(t => t.Id == id && t.RevogadoEm == null && t.ExpiraEm > agora && t.Usos < t.UsosMaximos)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Usos, t => t.Usos + 1), cancellationToken) == 1;

    public void Adicionar(TokenRegistroAgente token) => context.TokensRegistroAgente.Add(token);

    public Task SalvarAlteracoesAsync(CancellationToken cancellationToken) => context.SaveChangesAsync(cancellationToken);
}
