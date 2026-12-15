using JpHelpDesk.Api.Data;
using JpHelpDesk.Api.Data.Extensions;
using JpHelpDesk.Api.DTOs.Common;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace JpHelpDesk.Api.Repositories;

public interface ISessaoRemotaRepository
{
    Task<SessaoRemota?> ObterAsync(Guid sessaoId, CancellationToken cancellationToken);

    /// <summary>Sessão em andamento no computador (há no máximo uma).</summary>
    Task<SessaoRemota?> ObterEmAndamentoAsync(Guid dispositivoId, CancellationToken cancellationToken);

    /// <summary>Sessões em andamento ligadas a uma conexão (do agente ou do técnico) que caiu.</summary>
    Task<List<SessaoRemota>> ListarEmAndamentoDaConexaoAsync(string conexaoId, CancellationToken cancellationToken);

    /// <summary>Sessões não assistidas em andamento de um técnico (a permissão dele foi retirada).</summary>
    Task<List<SessaoRemota>> ListarNaoAssistidasEmAndamentoAsync(int usuarioId, CancellationToken cancellationToken);

    /// <summary>
    /// Pedidos do técnico desde um instante (qualquer status: cada linha é um pedido que chegou ao computador), para o
    /// limite de pedidos.
    /// </summary>
    Task<List<PedidoAcessoRemoto>> ListarPedidosDoTecnicoAsync(int usuarioId, DateTimeOffset desde, CancellationToken cancellationToken);

    /// <summary>Histórico do computador, mais recentes primeiro.</summary>
    Task<ResultadoPaginado<SessaoRemota>> ListarAsync(Guid dispositivoId, PaginacaoQuery paginacao, CancellationToken cancellationToken);

    void Adicionar(SessaoRemota sessao);
    Task SalvarAlteracoesAsync(CancellationToken cancellationToken);
}

public class SessaoRemotaRepository(AppDbContext context) : ISessaoRemotaRepository
{
    private static readonly StatusSessaoRemota[] EmAndamento =
        [StatusSessaoRemota.Solicitada, StatusSessaoRemota.AguardandoAceite, StatusSessaoRemota.Conectando, StatusSessaoRemota.Ativa];

    public Task<SessaoRemota?> ObterAsync(Guid sessaoId, CancellationToken cancellationToken) =>
        ComRelacionados().FirstOrDefaultAsync(s => s.Id == sessaoId, cancellationToken);

    public Task<SessaoRemota?> ObterEmAndamentoAsync(Guid dispositivoId, CancellationToken cancellationToken) =>
        ComRelacionados().FirstOrDefaultAsync(s => s.DispositivoId == dispositivoId && EmAndamento.Contains(s.Status), cancellationToken);

    public Task<List<SessaoRemota>> ListarEmAndamentoDaConexaoAsync(string conexaoId, CancellationToken cancellationToken) =>
        ComRelacionados()
            .Where(s => (s.ConexaoAgenteId == conexaoId || s.ConexaoTecnicoId == conexaoId) && EmAndamento.Contains(s.Status))
            .ToListAsync(cancellationToken);

    public Task<List<SessaoRemota>> ListarNaoAssistidasEmAndamentoAsync(int usuarioId, CancellationToken cancellationToken) =>
        ComRelacionados()
            .Where(s => s.UsuarioId == usuarioId && s.Modo == ModoSessaoRemota.NaoAssistido && EmAndamento.Contains(s.Status))
            .ToListAsync(cancellationToken);

    public Task<List<PedidoAcessoRemoto>> ListarPedidosDoTecnicoAsync(int usuarioId, DateTimeOffset desde, CancellationToken cancellationToken) =>
        context.SessoesRemotas.AsNoTracking()
            .Where(s => s.UsuarioId == usuarioId && s.SolicitadaEm > desde)
            .Select(s => new PedidoAcessoRemoto(s.DispositivoId, s.SolicitadaEm))
            .ToListAsync(cancellationToken);

    public Task<ResultadoPaginado<SessaoRemota>> ListarAsync(Guid dispositivoId, PaginacaoQuery paginacao, CancellationToken cancellationToken) =>
        ComRelacionados().AsNoTracking()
            .Where(s => s.DispositivoId == dispositivoId)
            .OrderByDescending(s => s.SolicitadaEm)
            .ToResultadoPaginadoAsync(paginacao, cancellationToken);

    public void Adicionar(SessaoRemota sessao) => context.SessoesRemotas.Add(sessao);

    public Task SalvarAlteracoesAsync(CancellationToken cancellationToken) => context.SaveChangesAsync(cancellationToken);

    private IQueryable<SessaoRemota> ComRelacionados() =>
        context.SessoesRemotas.Include(s => s.Usuario).Include(s => s.EncerradaPor).Include(s => s.Dispositivo);
}
