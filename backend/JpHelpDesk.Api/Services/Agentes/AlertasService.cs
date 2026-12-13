using JpHelpDesk.Api.DTOs.Alertas;
using JpHelpDesk.Api.Exceptions;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Models.Enums;
using JpHelpDesk.Api.Repositories;
using JpHelpDesk.Api.Services.Security;

namespace JpHelpDesk.Api.Services.Agentes;

/// <summary>Painel de alertas, regras globais e serviços monitorados (Fase 5d — ADR-020).</summary>
public interface IAlertasService
{
    Task<IReadOnlyList<RegraAlertaResponse>> ListarRegrasAsync(CancellationToken cancellationToken);

    /// <summary>Altera uma regra (só ADMIN; o controller exige a política). Vale a partir da próxima avaliação.</summary>
    Task<RegraAlertaResponse> AtualizarRegraAsync(
        TipoAlerta tipo, AtualizarRegraAlertaRequest request, string? ip, CancellationToken cancellationToken);

    /// <summary>Alertas abertos e os resolvidos mais recentes, de todos os computadores ou de um.</summary>
    Task<AlertasResponse> ListarAsync(Guid? dispositivoId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ServicoMonitoradoResponse>> ListarServicosMonitoradosAsync(Guid dispositivoId, CancellationToken cancellationToken);

    Task<ServicoMonitoradoResponse> MonitorarServicoAsync(
        Guid dispositivoId, MonitorarServicoRequest request, string? ip, CancellationToken cancellationToken);

    Task DeixarDeMonitorarAsync(Guid dispositivoId, int servicoId, string? ip, CancellationToken cancellationToken);
}

public class AlertasService(
    IAlertaRepository repositorio,
    IDispositivoRepository dispositivos,
    IUsuarioAtual usuarioAtual,
    IAuditoriaService auditoria,
    TimeProvider timeProvider) : IAlertasService
{
    public async Task<IReadOnlyList<RegraAlertaResponse>> ListarRegrasAsync(CancellationToken cancellationToken) =>
        (await repositorio.ListarRegrasAsync(cancellationToken)).Select(RegraAlertaResponse.FromEntity).ToList();

    public async Task<RegraAlertaResponse> AtualizarRegraAsync(
        TipoAlerta tipo, AtualizarRegraAlertaRequest request, string? ip, CancellationToken cancellationToken)
    {
        var regra = await repositorio.ObterRegraAsync(tipo, cancellationToken)
            ?? throw new RecursoNaoEncontradoException($"Regra {tipo.ToApiString()} não encontrada.");

        var (minima, maxima) = RegraAlertaResponse.FaixaDuracao(tipo);
        var duracao = request.DuracaoMinutos!.Value;
        if (duracao < minima || duracao > maxima)
        {
            throw new RegraNegocioException($"A duração deve ficar entre {minima} e {maxima} minutos.");
        }

        int? limite = null;
        if (RegraAlerta.TemLimite(tipo))
        {
            limite = request.LimitePercentual
                ?? throw new RegraNegocioException("Informe o limite em percentual.");
            if (limite < LimitesAlertas.LimitePercentualMinimo || limite > LimitesAlertas.LimitePercentualMaximo)
            {
                throw new RegraNegocioException(
                    $"O limite deve ficar entre {LimitesAlertas.LimitePercentualMinimo}% e {LimitesAlertas.LimitePercentualMaximo}%.");
            }
        }

        var antes = Descrever(regra);
        var usuario = await usuarioAtual.ObterAsync(cancellationToken);
        regra.Ativa = request.Ativa!.Value;
        regra.LimitePercentual = limite;
        regra.DuracaoMinutos = duracao;
        var depois = Descrever(regra);
        if (antes == depois)
        {
            return RegraAlertaResponse.FromEntity(regra); // Nada mudou: sem auditoria.
        }

        regra.AtualizadaEm = timeProvider.GetUtcNow();
        regra.AtualizadaPorId = usuario.Id;
        await repositorio.SalvarAlteracoesAsync(cancellationToken);
        await auditoria.RegistrarAsync(AcoesAuditoria.RegraAlertaAlterada,
            $"Regra de alerta {tipo.ToApiString()} alterada por {usuario.Nome}: {antes} → {depois}.", usuario.Id, null, ip, cancellationToken);

        return RegraAlertaResponse.FromEntity((await repositorio.ObterRegraAsync(tipo, cancellationToken))!);
    }

    public async Task<AlertasResponse> ListarAsync(Guid? dispositivoId, CancellationToken cancellationToken)
    {
        if (dispositivoId is { } id)
        {
            await GarantirDispositivoAsync(id, cancellationToken);
        }

        var abertos = await repositorio.ListarAbertosAsync(dispositivoId, cancellationToken);
        var resolvidos = await repositorio.ListarResolvidosAsync(dispositivoId, LimitesAlertas.MaximoResolvidosListados, cancellationToken);
        return new AlertasResponse(
            abertos.Select(AlertaResponse.FromEntity).ToList(),
            resolvidos.Select(AlertaResponse.FromEntity).ToList());
    }

    public async Task<IReadOnlyList<ServicoMonitoradoResponse>> ListarServicosMonitoradosAsync(
        Guid dispositivoId, CancellationToken cancellationToken)
    {
        await GarantirDispositivoAsync(dispositivoId, cancellationToken);
        return (await repositorio.ListarServicosAsync(dispositivoId, cancellationToken)).Select(ServicoMonitoradoResponse.FromEntity).ToList();
    }

    public async Task<ServicoMonitoradoResponse> MonitorarServicoAsync(
        Guid dispositivoId, MonitorarServicoRequest request, string? ip, CancellationToken cancellationToken)
    {
        var dispositivo = await GarantirDispositivoAsync(dispositivoId, cancellationToken);
        if (!dispositivo.Ativo)
        {
            throw new RegraNegocioException("Dispositivo revogado.");
        }

        var nome = request.Nome.Trim();
        var exibicao = string.IsNullOrWhiteSpace(request.NomeExibicao) ? nome : request.NomeExibicao.Trim();
        if (!NomeValido(nome) || !NomeValido(exibicao))
        {
            throw new RegraNegocioException("Nome de serviço inválido.");
        }

        if (await repositorio.ServicoExisteAsync(dispositivoId, nome, cancellationToken))
        {
            throw new ConflitoException($"O serviço \"{nome}\" já é monitorado neste computador.");
        }

        if (await repositorio.ContarServicosAsync(dispositivoId, cancellationToken) >= LimitesAlertas.MaximoServicosPorDispositivo)
        {
            throw new RegraNegocioException(
                $"Cada computador pode ter no máximo {LimitesAlertas.MaximoServicosPorDispositivo} serviços monitorados.");
        }

        var usuario = await usuarioAtual.ObterAsync(cancellationToken);
        var servico = new ServicoMonitorado
        {
            DispositivoId = dispositivoId,
            Nome = nome,
            NomeExibicao = exibicao,
            CriadoEm = timeProvider.GetUtcNow(),
            CriadoPorId = usuario.Id
        };
        repositorio.Adicionar(servico);
        await repositorio.SalvarAlteracoesAsync(cancellationToken);
        await auditoria.RegistrarAsync(AcoesAuditoria.ServicoMonitoradoAdicionado,
            $"{usuario.Nome} passou a monitorar o serviço \"{nome}\" em '{dispositivo.Hostname}'.", usuario.Id, dispositivoId, ip,
            cancellationToken);

        return new ServicoMonitoradoResponse(servico.Id, servico.Nome, servico.NomeExibicao, servico.CriadoEm, usuario.Nome, null, null, null);
    }

    public async Task DeixarDeMonitorarAsync(Guid dispositivoId, int servicoId, string? ip, CancellationToken cancellationToken)
    {
        var dispositivo = await GarantirDispositivoAsync(dispositivoId, cancellationToken);
        var servico = await repositorio.ObterServicoAsync(dispositivoId, servicoId, cancellationToken)
            ?? throw new RecursoNaoEncontradoException($"Serviço monitorado {servicoId} não encontrado.");

        var usuario = await usuarioAtual.ObterAsync(cancellationToken);
        repositorio.Remover(servico);
        await repositorio.SalvarAlteracoesAsync(cancellationToken);

        // Um alerta aberto deste serviço é resolvido na próxima avaliação ("deixou de ser monitorado").
        await auditoria.RegistrarAsync(AcoesAuditoria.ServicoMonitoradoRemovido,
            $"{usuario.Nome} deixou de monitorar o serviço \"{servico.Nome}\" em '{dispositivo.Hostname}'.", usuario.Id, dispositivoId,
            ip, cancellationToken);
    }

    private async Task<Dispositivo> GarantirDispositivoAsync(Guid dispositivoId, CancellationToken cancellationToken) =>
        await dispositivos.ObterPorIdAsync(dispositivoId, cancellationToken)
            ?? throw new RecursoNaoEncontradoException($"Dispositivo {dispositivoId} não encontrado.");

    private static bool NomeValido(string nome) =>
        nome.Length is > 0 and <= LimitesGerenciamento.MaximoCaracteresNome && !nome.Any(char.IsControl)
        && nome.IndexOfAny(['\\', '/']) < 0;

    private static string Descrever(RegraAlerta regra) =>
        (regra.Ativa ? "ativa" : "desligada")
        + (regra.LimitePercentual is { } limite ? $", {limite}%" : string.Empty)
        + $", {regra.DuracaoMinutos} min";
}

/// <summary>
/// Avalia os alertas a cada minuto (a primeira rodada, 1 minuto depois de a API subir). Uma falha fica no log e a
/// próxima rodada tenta de novo: nunca derruba a API. Desligável por configuração ("Alertas:AvaliacaoAutomatica"),
/// o que os testes usam para chamar <see cref="IAvaliacaoAlertas"/> na hora certa.
/// </summary>
public sealed class AvaliadorAlertas(
    IServiceScopeFactory escopos, IConfiguration configuracao, TimeProvider timeProvider, ILogger<AvaliadorAlertas> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuracao.GetValue("Alertas:AvaliacaoAutomatica", true))
        {
            return;
        }

        var monitorandoDesde = timeProvider.GetUtcNow();
        try
        {
            await Task.Delay(LimitesAlertas.IntervaloAvaliacao, timeProvider, stoppingToken);
            using var relogio = new PeriodicTimer(LimitesAlertas.IntervaloAvaliacao, timeProvider);
            do
            {
                await AvaliarAsync(monitorandoDesde, stoppingToken);
            }
            while (await relogio.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task AvaliarAsync(DateTimeOffset monitorandoDesde, CancellationToken cancellationToken)
    {
        try
        {
            await using var escopo = escopos.CreateAsyncScope();
            await escopo.ServiceProvider.GetRequiredService<IAvaliacaoAlertas>().AvaliarAsync(monitorandoDesde, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "Alertas: a avaliação falhou; nova tentativa em 1 minuto.");
        }
    }
}
