using System.Text;
using System.Threading.Channels;
using HelpDesk.Agent.Core.Armazenamento;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Sistema;
using Microsoft.Extensions.Logging;

namespace HelpDesk.Agent.Communication;

/// <summary>Chamadas do terminal ao servidor (no runtime, métodos do hub; nos testes, um canal falso).</summary>
public interface ICanalComandos
{
    /// <returns>false = o servidor não quer mais o comando (cancelado antes de começar).</returns>
    Task<bool> IniciarAsync(Guid comandoId, CancellationToken ct);

    Task EnviarSaidaAsync(SaidaComandoAgente saida, CancellationToken ct);

    Task FinalizarAsync(FinalizacaoComandoAgente finalizacao, CancellationToken ct);
}

/// <summary>
/// Terminal remoto no agente (Fase 3 — ADR-014). Recebe <see cref="ComandoRemotoAgente"/> do servidor e:
/// <list type="number">
/// <item>recusa se o terminal não foi liberado nesta máquina (trava local no agent.json, que o servidor não altera);</item>
/// <item>confere os limites de novo (o servidor já confere; aqui é defesa em profundidade);</item>
/// <item>executa um comando por vez, com timeout, cancelamento e saída enviada aos poucos (no máximo 1 Mi caracteres);</item>
/// <item>registra cada comando no log local (e no Visualizador de Eventos, como serviço) — trilha na própria máquina.</item>
/// </list>
/// Se o canal com o servidor cair, o comando é encerrado: nada roda sem alguém acompanhando.
/// </summary>
public sealed class TerminalRemoto(
    IFonteConfiguracao configuracao,
    IExecutorProcessos executor,
    TimeProvider tempo,
    ILogger<TerminalRemoto> logger)
{
    /// <summary>Junta a saída por este tempo antes de enviar (menos chamadas ao servidor).</summary>
    internal static TimeSpan IntervaloEnvio { get; set; } = TimeSpan.FromMilliseconds(250);

    private static readonly TimeSpan EsperaEncerramento = TimeSpan.FromSeconds(30);

    private readonly Lock _trava = new();
    private Execucao? _atual;

    /// <summary>Recebe o comando e volta na hora (a execução segue em segundo plano).</summary>
    /// <param name="conexao">Vida do canal WSS: cancelado quando ele cai, encerra o comando.</param>
    public void Receber(ComandoRemotoAgente comando, ICanalComandos canal, CancellationToken conexao)
    {
        lock (_trava)
        {
            if (_atual is { Tarefa.IsCompleted: false })
            {
                _ = RecusarAsync(comando.ComandoId, canal, "Outro comando já está em execução neste computador.", conexao);
                return;
            }

            var execucao = new Execucao(comando.ComandoId);
            execucao.Tarefa = Task.Run(() => ExecutarAsync(comando, execucao, canal, conexao), CancellationToken.None);
            _atual = execucao;
        }
    }

    /// <summary>Pedido de cancelamento do técnico (ignora IDs que não estão rodando).</summary>
    public void Cancelar(Guid comandoId)
    {
        lock (_trava)
        {
            if (_atual is { } atual && atual.ComandoId == comandoId && !atual.Tarefa.IsCompleted)
            {
                logger.LogInformation("Cancelamento do comando {ComandoId} pedido pelo servidor.", comandoId);
                atual.Cancelamento.Cancel();
            }
        }
    }

    /// <summary>Espera o comando em andamento terminar (queda do canal, parada do serviço, testes).</summary>
    public async Task AguardarAsync()
    {
        Task? tarefa;
        lock (_trava)
        {
            tarefa = _atual?.Tarefa;
        }

        if (tarefa is not null)
        {
            try
            {
                await tarefa.WaitAsync(EsperaEncerramento);
            }
            catch (TimeoutException)
            {
                logger.LogWarning("O comando em andamento não terminou em {Segundos} s após o encerramento.", EsperaEncerramento.TotalSeconds);
            }
        }
    }

    /// <summary>A trava local: só "terminalRemoto": true no agent.json libera. Erro de leitura = travado.</summary>
    public bool Liberado()
    {
        try
        {
            return configuracao.Ler().TerminalRemoto;
        }
        catch (Exception e) when (e is ConfiguracaoInvalidaException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private async Task ExecutarAsync(ComandoRemotoAgente comando, Execucao execucao, ICanalComandos canal, CancellationToken conexao)
    {
        try
        {
            if (!Liberado())
            {
                logger.LogWarning("Comando {ComandoId} recusado: o terminal remoto não está liberado neste computador.", comando.ComandoId);
                await RecusarAsync(comando.ComandoId, canal,
                    "O terminal remoto não está liberado neste computador (agent.json: terminalRemoto).", conexao);
                return;
            }

            if (Validar(comando) is { } motivo)
            {
                logger.LogWarning("Comando {ComandoId} recusado: {Motivo}", comando.ComandoId, motivo);
                await RecusarAsync(comando.ComandoId, canal, motivo, conexao);
                return;
            }

            logger.LogInformation("Terminal remoto: executando o comando {ComandoId} ({Shell}, limite {Timeout} s): {Comando}",
                comando.ComandoId, comando.Shell, comando.TimeoutSegundos, Resumir(comando.Comando, 500));

            if (!await canal.IniciarAsync(comando.ComandoId, conexao))
            {
                logger.LogInformation("Comando {ComandoId} cancelado antes de começar.", comando.ComandoId);
                return;
            }

            await ExecutarProcessoAsync(comando, execucao, canal, conexao);
        }
        catch (Exception e) when (conexao.IsCancellationRequested)
        {
            logger.LogWarning("Canal com o servidor encerrado durante o comando {ComandoId}: {Erro}", comando.ComandoId, e.Message);
        }
        catch (Exception e)
        {
            logger.LogError(e, "Falha no terminal remoto ao tratar o comando {ComandoId}.", comando.ComandoId);
        }
    }

    private async Task ExecutarProcessoAsync(ComandoRemotoAgente comando, Execucao execucao, ICanalComandos canal, CancellationToken conexao)
    {
        using var limiteTempo = new CancellationTokenSource(TimeSpan.FromSeconds(comando.TimeoutSegundos), tempo);
        using var falhaEnvio = new CancellationTokenSource();
        using var fim = CancellationTokenSource.CreateLinkedTokenSource(
            conexao, execucao.Cancelamento.Token, limiteTempo.Token, falhaEnvio.Token);

        var saida = new SaidaLimitada();
        var envio = EnviarSaidaAsync(comando.ComandoId, saida, canal, falhaEnvio, conexao);

        int? codigo = null;
        string? falha = null;
        try
        {
            codigo = await executor.ExecutarAsync(new PedidoProcesso(comando.Shell, comando.Comando), saida.Adicionar, fim.Token);
        }
        catch (FalhaInicioProcessoException e)
        {
            falha = e.Message;
        }
        finally
        {
            saida.Concluir();
        }

        await envio; // o que já saiu do processo vai para o servidor antes do status final

        string status;
        if (falha is not null)
        {
            status = StatusFinalComando.Falhou;
        }
        else if (codigo is not null)
        {
            status = StatusFinalComando.Concluido;
        }
        else if (execucao.Cancelamento.IsCancellationRequested)
        {
            status = StatusFinalComando.Cancelado;
        }
        else if (limiteTempo.IsCancellationRequested)
        {
            status = StatusFinalComando.TempoEsgotado;
        }
        else
        {
            // Canal caiu (ou o envio falhou): o servidor marca como interrompido; não há a quem avisar.
            logger.LogWarning("Comando {ComandoId} encerrado porque o canal com o servidor caiu.", comando.ComandoId);
            return;
        }

        var mensagem = status switch
        {
            StatusFinalComando.Falhou => falha,
            StatusFinalComando.TempoEsgotado => $"Encerrado após {comando.TimeoutSegundos} s (tempo limite).",
            _ => null
        };

        await canal.FinalizarAsync(new FinalizacaoComandoAgente(comando.ComandoId, status, codigo, saida.Truncada, mensagem), conexao);
        logger.LogInformation("Terminal remoto: comando {ComandoId} terminou: {Status}{Codigo}.",
            comando.ComandoId, status, codigo is null ? string.Empty : $" (código {codigo})");
    }

    /// <summary>
    /// Envia a saída em trechos de até 8000 caracteres, juntando o que chega em <see cref="IntervaloEnvio"/>.
    /// Se o envio falhar, encerra o comando (sem canal, ninguém acompanha).
    /// </summary>
    private async Task EnviarSaidaAsync(Guid comandoId, SaidaLimitada saida, ICanalComandos canal, CancellationTokenSource falhaEnvio, CancellationToken conexao)
    {
        var sequencia = 0;
        try
        {
            while (await saida.Leitor.WaitToReadAsync(conexao))
            {
                await Task.Delay(IntervaloEnvio, conexao);
                foreach (var (fluxo, texto) in Agrupar(saida.Leitor))
                {
                    await canal.EnviarSaidaAsync(new SaidaComandoAgente(comandoId, sequencia++, fluxo, texto), conexao);
                }
            }
        }
        catch (Exception e)
        {
            if (!conexao.IsCancellationRequested)
            {
                logger.LogWarning("Falha ao enviar a saída do comando {ComandoId}: {Erro}. Encerrando o comando.", comandoId, e.Message);
            }

            await falhaEnvio.CancelAsync();
        }
    }

    /// <summary>Junta pedaços seguidos do mesmo fluxo em trechos de até <see cref="LimitesComando.MaximoCaracteresPorTrecho"/>.</summary>
    internal static IEnumerable<(string Fluxo, string Texto)> Agrupar(ChannelReader<(FluxoProcesso Fluxo, string Texto)> leitor)
    {
        FluxoProcesso? atual = null;
        var buffer = new StringBuilder();

        while (leitor.TryRead(out var pedaco))
        {
            if (atual is not null && pedaco.Fluxo != atual && buffer.Length > 0)
            {
                yield return (Nome(atual.Value), buffer.ToString());
                buffer.Clear();
            }

            atual = pedaco.Fluxo;
            var texto = pedaco.Texto.AsMemory();
            while (texto.Length > 0)
            {
                var cabe = Math.Min(texto.Length, LimitesComando.MaximoCaracteresPorTrecho - buffer.Length);
                buffer.Append(texto.Span[..cabe]);
                texto = texto[cabe..];
                if (buffer.Length == LimitesComando.MaximoCaracteresPorTrecho)
                {
                    yield return (Nome(atual.Value), buffer.ToString());
                    buffer.Clear();
                }
            }
        }

        if (atual is not null && buffer.Length > 0)
        {
            yield return (Nome(atual.Value), buffer.ToString());
        }
    }

    internal static string? Validar(ComandoRemotoAgente comando)
    {
        if (comando.Shell is not (ShellsComando.PowerShell or ShellsComando.Cmd))
        {
            return $"Interpretador não suportado: {comando.Shell}.";
        }

        if (string.IsNullOrWhiteSpace(comando.Comando) || comando.Comando.Length > LimitesComando.MaximoCaracteresComando)
        {
            return "Comando vazio ou maior que o permitido.";
        }

        if (comando.TimeoutSegundos is < LimitesComando.TimeoutMinimoSegundos or > LimitesComando.TimeoutMaximoSegundos)
        {
            return "Tempo limite fora da faixa permitida.";
        }

        if (comando.Shell == ShellsComando.Cmd && comando.Comando.AsSpan().ContainsAny('\r', '\n'))
        {
            return "No CMD o comando deve ter uma linha só.";
        }

        return null;
    }

    private async Task RecusarAsync(Guid comandoId, ICanalComandos canal, string motivo, CancellationToken conexao)
    {
        try
        {
            await canal.FinalizarAsync(new FinalizacaoComandoAgente(comandoId, StatusFinalComando.Recusado, null, false, motivo), conexao);
        }
        catch (Exception e)
        {
            logger.LogWarning("Não foi possível avisar a recusa do comando {ComandoId}: {Erro}", comandoId, e.Message);
        }
    }

    private static string Nome(FluxoProcesso fluxo) => fluxo == FluxoProcesso.Erro ? FluxosSaida.Erro : FluxosSaida.Saida;

    private static string Resumir(string texto, int maximo) =>
        texto.Length > maximo ? texto[..maximo] + "…" : texto;

    private sealed class Execucao(Guid comandoId)
    {
        public Guid ComandoId { get; } = comandoId;

        /// <summary>Sem timer: não precisa de Dispose (e Cancelar pode chegar a qualquer momento).</summary>
        public CancellationTokenSource Cancelamento { get; } = new();
        public Task Tarefa { get; set; } = Task.CompletedTask;
    }

    /// <summary>
    /// Saída do processo com teto de <see cref="LimitesComando.MaximoCaracteresSaida"/>: o que passar é descartado
    /// (o processo continua até terminar ou o timeout). A memória do agente fica limitada.
    /// </summary>
    private sealed class SaidaLimitada
    {
        private readonly Channel<(FluxoProcesso, string)> _canal =
            Channel.CreateUnbounded<(FluxoProcesso, string)>(new UnboundedChannelOptions { SingleReader = true });

        private readonly Lock _trava = new();
        private int _total;

        public bool Truncada { get; private set; }

        public ChannelReader<(FluxoProcesso Fluxo, string Texto)> Leitor => _canal.Reader;

        public void Adicionar(FluxoProcesso fluxo, string texto)
        {
            lock (_trava)
            {
                var restante = LimitesComando.MaximoCaracteresSaida - _total;
                if (restante <= 0)
                {
                    Truncada = true;
                    return;
                }

                if (texto.Length > restante)
                {
                    texto = texto[..restante];
                    Truncada = true;
                }

                _total += texto.Length;
                _canal.Writer.TryWrite((fluxo, texto));
            }
        }

        public void Concluir() => _canal.Writer.TryComplete();
    }
}
