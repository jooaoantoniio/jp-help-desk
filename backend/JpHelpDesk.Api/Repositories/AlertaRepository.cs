using JpHelpDesk.Api.Data;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace JpHelpDesk.Api.Repositories;

/// <summary>Resumo das amostras de um dispositivo numa janela, para um recurso (CPU, memória ou disco).</summary>
public record JanelaRecurso(Guid DispositivoId, int Amostras, double Minimo, double Maximo, DateTimeOffset Primeira);

/// <summary>Dispositivo ativo, com o que a avaliação de alertas precisa.</summary>
public record DispositivoAvaliado(Guid Id, string Hostname, DateTimeOffset RegistradoEm, DateTimeOffset? UltimoContatoEm);

public interface IAlertaRepository
{
    Task<IReadOnlyList<RegraAlerta>> ListarRegrasAsync(CancellationToken cancellationToken);
    Task<RegraAlerta?> ObterRegraAsync(TipoAlerta tipo, CancellationToken cancellationToken);

    /// <summary>Alertas abertos (sem rastreamento), mais recentes primeiro.</summary>
    Task<IReadOnlyList<Alerta>> ListarAbertosAsync(Guid? dispositivoId, CancellationToken cancellationToken);

    /// <summary>Os <paramref name="maximo"/> alertas resolvidos mais recentes (sem rastreamento).</summary>
    Task<IReadOnlyList<Alerta>> ListarResolvidosAsync(Guid? dispositivoId, int maximo, CancellationToken cancellationToken);

    /// <summary>Alertas abertos rastreados, com o chamado, para a avaliação resolver.</summary>
    Task<List<Alerta>> ListarAbertosParaAvaliarAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Chamado ainda em aberto (ABERTO, EM_ATENDIMENTO ou AGUARDANDO_USUARIO) de um alerta anterior da mesma situação:
    /// se a situação volta enquanto alguém cuida dela, o alerta novo entra nesse chamado em vez de abrir outro.
    /// </summary>
    Task<Chamado?> ChamadoEmAbertoDaMesmaSituacaoAsync(
        Guid dispositivoId, TipoAlerta tipo, string chave, CancellationToken cancellationToken);

    Task<IReadOnlyList<DispositivoAvaliado>> ListarDispositivosAtivosAsync(CancellationToken cancellationToken);

    /// <summary>Resumo por dispositivo das amostras coletadas desde <paramref name="desde"/>, para um recurso.</summary>
    Task<IReadOnlyList<JanelaRecurso>> ResumirJanelaAsync(TipoAlerta recurso, DateTimeOffset desde, CancellationToken cancellationToken);

    Task<IReadOnlyList<ServicoMonitorado>> ListarServicosAsync(Guid dispositivoId, CancellationToken cancellationToken);

    /// <summary>Serviços monitorados (rastreados) de todos os dispositivos, para a avaliação.</summary>
    Task<List<ServicoMonitorado>> ListarServicosParaAvaliarAsync(CancellationToken cancellationToken);

    Task<ServicoMonitorado?> ObterServicoAsync(Guid dispositivoId, int id, CancellationToken cancellationToken);
    Task<int> ContarServicosAsync(Guid dispositivoId, CancellationToken cancellationToken);
    Task<bool> ServicoExisteAsync(Guid dispositivoId, string nome, CancellationToken cancellationToken);

    Task<Usuario?> ObterUsuarioSistemaAsync(CancellationToken cancellationToken);
    Task<Categoria?> ObterCategoriaPorNomeAsync(string nome, CancellationToken cancellationToken);

    void Adicionar(Alerta alerta);
    void Adicionar(ServicoMonitorado servico);
    void Adicionar(Chamado chamado);
    void Adicionar(Usuario usuario);
    void Adicionar(Categoria categoria);
    void Remover(ServicoMonitorado servico);
    Task SalvarAlteracoesAsync(CancellationToken cancellationToken);
}

public class AlertaRepository(AppDbContext context) : IAlertaRepository
{
    public async Task<IReadOnlyList<RegraAlerta>> ListarRegrasAsync(CancellationToken cancellationToken) =>
        await context.RegrasAlerta.Include(r => r.AtualizadaPor).OrderBy(r => r.Tipo).ToListAsync(cancellationToken);

    public Task<RegraAlerta?> ObterRegraAsync(TipoAlerta tipo, CancellationToken cancellationToken) =>
        context.RegrasAlerta.Include(r => r.AtualizadaPor).FirstOrDefaultAsync(r => r.Tipo == tipo, cancellationToken);

    public async Task<IReadOnlyList<Alerta>> ListarAbertosAsync(Guid? dispositivoId, CancellationToken cancellationToken) =>
        await DoDispositivo(dispositivoId)
            .Where(a => a.ResolvidoEm == null)
            .OrderByDescending(a => a.AbertoEm)
            .ThenByDescending(a => a.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Alerta>> ListarResolvidosAsync(Guid? dispositivoId, int maximo, CancellationToken cancellationToken) =>
        await DoDispositivo(dispositivoId)
            .Where(a => a.ResolvidoEm != null)
            .OrderByDescending(a => a.ResolvidoEm)
            .ThenByDescending(a => a.Id)
            .Take(maximo)
            .ToListAsync(cancellationToken);

    public Task<List<Alerta>> ListarAbertosParaAvaliarAsync(CancellationToken cancellationToken) =>
        context.Alertas
            .Include(a => a.Chamado)
            .Where(a => a.ResolvidoEm == null)
            .ToListAsync(cancellationToken);

    public Task<Chamado?> ChamadoEmAbertoDaMesmaSituacaoAsync(
        Guid dispositivoId, TipoAlerta tipo, string chave, CancellationToken cancellationToken) =>
        context.Alertas
            .Where(a => a.DispositivoId == dispositivoId && a.Tipo == tipo && a.Chave == chave && a.Chamado != null
                && FluxoStatusChamado.StatusEmAberto.Contains(a.Chamado.Status))
            .OrderByDescending(a => a.AbertoEm)
            .Select(a => a.Chamado!)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<DispositivoAvaliado>> ListarDispositivosAtivosAsync(CancellationToken cancellationToken) =>
        await context.Dispositivos.AsNoTracking()
            .Where(d => d.Ativo)
            .Select(d => new DispositivoAvaliado(d.Id, d.Hostname, d.RegistradoEm, d.UltimoContatoEm))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<JanelaRecurso>> ResumirJanelaAsync(
        TipoAlerta recurso, DateTimeOffset desde, CancellationToken cancellationToken)
    {
        var amostras = context.AmostrasMetricas.AsNoTracking().Where(a => a.ColetadaEm >= desde);

        // Uma consulta agrupada por dispositivo, só com a coluna do recurso (o disco pode faltar numa amostra).
        var valores = recurso switch
        {
            TipoAlerta.Cpu => amostras.Select(a => new { a.DispositivoId, Valor = a.CpuPercentual, a.ColetadaEm }),
            TipoAlerta.Memoria => amostras.Select(a => new { a.DispositivoId, Valor = a.MemoriaPercentual, a.ColetadaEm }),
            TipoAlerta.Disco => amostras.Where(a => a.DiscoPercentual != null)
                .Select(a => new { a.DispositivoId, Valor = a.DiscoPercentual!.Value, a.ColetadaEm }),
            _ => throw new ArgumentOutOfRangeException(nameof(recurso), recurso, "Tipo sem amostras.")
        };

        return await valores
            .GroupBy(v => v.DispositivoId)
            .Select(g => new JanelaRecurso(g.Key, g.Count(), g.Min(v => v.Valor), g.Max(v => v.Valor), g.Min(v => v.ColetadaEm)))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ServicoMonitorado>> ListarServicosAsync(Guid dispositivoId, CancellationToken cancellationToken) =>
        await context.ServicosMonitorados.AsNoTracking()
            .Include(s => s.CriadoPor)
            .Where(s => s.DispositivoId == dispositivoId)
            .OrderBy(s => s.NomeExibicao)
            .ToListAsync(cancellationToken);

    public Task<List<ServicoMonitorado>> ListarServicosParaAvaliarAsync(CancellationToken cancellationToken) =>
        context.ServicosMonitorados.ToListAsync(cancellationToken);

    public Task<ServicoMonitorado?> ObterServicoAsync(Guid dispositivoId, int id, CancellationToken cancellationToken) =>
        context.ServicosMonitorados.FirstOrDefaultAsync(s => s.Id == id && s.DispositivoId == dispositivoId, cancellationToken);

    public Task<int> ContarServicosAsync(Guid dispositivoId, CancellationToken cancellationToken) =>
        context.ServicosMonitorados.CountAsync(s => s.DispositivoId == dispositivoId, cancellationToken);

    public Task<bool> ServicoExisteAsync(Guid dispositivoId, string nome, CancellationToken cancellationToken) =>
        context.ServicosMonitorados.AnyAsync(s => s.DispositivoId == dispositivoId && s.Nome == nome, cancellationToken);

    public Task<Usuario?> ObterUsuarioSistemaAsync(CancellationToken cancellationToken) =>
        context.Usuarios.FirstOrDefaultAsync(u => u.Sistema && u.Email == LimitesAlertas.EmailUsuarioSistema, cancellationToken);

    public Task<Categoria?> ObterCategoriaPorNomeAsync(string nome, CancellationToken cancellationToken) =>
        context.Categorias.FirstOrDefaultAsync(c => c.Nome == nome, cancellationToken);

    public void Adicionar(Alerta alerta) => context.Alertas.Add(alerta);
    public void Adicionar(ServicoMonitorado servico) => context.ServicosMonitorados.Add(servico);
    public void Adicionar(Chamado chamado) => context.Chamados.Add(chamado);
    public void Adicionar(Usuario usuario) => context.Usuarios.Add(usuario);
    public void Adicionar(Categoria categoria) => context.Categorias.Add(categoria);
    public void Remover(ServicoMonitorado servico) => context.ServicosMonitorados.Remove(servico);

    public Task SalvarAlteracoesAsync(CancellationToken cancellationToken) => context.SaveChangesAsync(cancellationToken);

    private IQueryable<Alerta> DoDispositivo(Guid? dispositivoId)
    {
        var consulta = context.Alertas.AsNoTracking().Include(a => a.Dispositivo).Include(a => a.Chamado).AsQueryable();
        return dispositivoId is null ? consulta : consulta.Where(a => a.DispositivoId == dispositivoId);
    }
}
