using HelpDesk.Agent.Communication;

namespace HelpDesk.Agent.Service;

/// <summary>
/// Serviço em segundo plano: executa o <see cref="AgenteRuntime"/> enquanto o Windows Service estiver de pé.
/// Roda na sessão 0 (sem interface gráfica), independente de haver usuário logado.
/// </summary>
public sealed class AgenteWorker(AgenteRuntime runtime, ILogger<AgenteWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("JP Help Desk Agent {Versao} iniciado.", Versao.Atual);
        runtime.SituacaoAlterada += situacao => logger.LogDebug("Situação: {Situacao}", situacao);

        try
        {
            await runtime.ExecutarAsync(stoppingToken);
        }
        catch (Exception e) when (!stoppingToken.IsCancellationRequested)
        {
            // Não deveria acontecer (o runtime trata as falhas esperadas). Com o serviço parado,
            // a política de recuperação do Windows (configurada pelo instalador) o reinicia.
            logger.LogCritical(e, "Erro inesperado no agente; o serviço será encerrado.");
            throw;
        }

        logger.LogInformation("JP Help Desk Agent encerrado.");
    }
}

internal static class Versao
{
    public static string Atual { get; } =
        typeof(Versao).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
}
