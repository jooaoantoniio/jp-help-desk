using JpHelpDesk.Api.Data;
using JpHelpDesk.Api.Data.Extensions;
using JpHelpDesk.Api.DTOs.Common;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace JpHelpDesk.Api.Repositories;

public interface IComandoRepository
{
    /// <summary>Comando com técnico e quem cancelou (sem a saída).</summary>
    Task<ComandoRemoto?> ObterAsync(Guid comandoId, CancellationToken cancellationToken);

    /// <summary>Comando pendente ou em execução no dispositivo (há no máximo um).</summary>
    Task<ComandoRemoto?> ObterEmAndamentoAsync(Guid dispositivoId, CancellationToken cancellationToken);

    /// <summary>Comandos em andamento enviados por uma conexão do hub (para marcar como interrompidos quando ela cai).</summary>
    Task<List<ComandoRemoto>> ListarEmAndamentoDaConexaoAsync(string conexaoId, CancellationToken cancellationToken);

    /// <summary>Histórico do dispositivo, mais recentes primeiro.</summary>
    Task<ResultadoPaginado<ComandoRemoto>> ListarAsync(Guid dispositivoId, PaginacaoQuery paginacao, CancellationToken cancellationToken);

    Task<List<SaidaComando>> ListarSaidasAsync(Guid comandoId, int aPartirDe, CancellationToken cancellationToken);

    void Adicionar(ComandoRemoto comando);
    void AdicionarSaida(SaidaComando saida);
    Task SalvarAlteracoesAsync(CancellationToken cancellationToken);
}

public class ComandoRepository(AppDbContext context) : IComandoRepository
{
    public Task<ComandoRemoto?> ObterAsync(Guid comandoId, CancellationToken cancellationToken) =>
        ComRelacionados().FirstOrDefaultAsync(c => c.Id == comandoId, cancellationToken);

    public Task<ComandoRemoto?> ObterEmAndamentoAsync(Guid dispositivoId, CancellationToken cancellationToken) =>
        ComRelacionados().FirstOrDefaultAsync(c => c.DispositivoId == dispositivoId
            && (c.Status == StatusComando.Pendente || c.Status == StatusComando.Executando), cancellationToken);

    public Task<List<ComandoRemoto>> ListarEmAndamentoDaConexaoAsync(string conexaoId, CancellationToken cancellationToken) =>
        context.ComandosRemotos
            .Where(c => c.ConexaoId == conexaoId
                && (c.Status == StatusComando.Pendente || c.Status == StatusComando.Executando))
            .ToListAsync(cancellationToken);

    public Task<ResultadoPaginado<ComandoRemoto>> ListarAsync(Guid dispositivoId, PaginacaoQuery paginacao, CancellationToken cancellationToken) =>
        ComRelacionados().AsNoTracking()
            .Where(c => c.DispositivoId == dispositivoId)
            .OrderByDescending(c => c.SolicitadoEm)
            .ToResultadoPaginadoAsync(paginacao, cancellationToken);

    public Task<List<SaidaComando>> ListarSaidasAsync(Guid comandoId, int aPartirDe, CancellationToken cancellationToken) =>
        context.SaidasComando.AsNoTracking()
            .Where(s => s.ComandoId == comandoId && s.Sequencia >= aPartirDe)
            .OrderBy(s => s.Sequencia)
            .ToListAsync(cancellationToken);

    public void Adicionar(ComandoRemoto comando) => context.ComandosRemotos.Add(comando);

    public void AdicionarSaida(SaidaComando saida) => context.SaidasComando.Add(saida);

    public Task SalvarAlteracoesAsync(CancellationToken cancellationToken) => context.SaveChangesAsync(cancellationToken);

    private IQueryable<ComandoRemoto> ComRelacionados() =>
        context.ComandosRemotos.Include(c => c.Usuario).Include(c => c.CanceladoPor);
}
