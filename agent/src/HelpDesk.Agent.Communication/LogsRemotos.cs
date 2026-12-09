using System.Threading.Channels;
using HelpDesk.Agent.Core.Contratos;
using Microsoft.Extensions.Logging;

namespace HelpDesk.Agent.Communication;

/// <summary>
/// Fila em memória dos logs a enviar ao servidor. Limitada: se o agente ficar muito tempo offline,
/// os registros mais antigos são descartados (o log completo continua no arquivo local).
/// </summary>
public sealed class FilaLogsRemotos(int capacidade = 1000)
{
    private readonly Channel<LogAgenteEntrada> _canal = Channel.CreateBounded<LogAgenteEntrada>(
        new BoundedChannelOptions(capacidade) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    public void Enfileirar(LogAgenteEntrada entrada) => _canal.Writer.TryWrite(entrada);

    public List<LogAgenteEntrada> RetirarLote(int maximo)
    {
        var lote = new List<LogAgenteEntrada>(maximo);
        while (lote.Count < maximo && _canal.Reader.TryRead(out var entrada))
        {
            lote.Add(entrada);
        }

        return lote;
    }
}

/// <summary>
/// Provedor de log que copia avisos e erros para a <see cref="FilaLogsRemotos"/>.
/// </summary>
public sealed class RemotoLoggerProvider(FilaLogsRemotos fila, TimeProvider tempo) : ILoggerProvider
{
    /// <summary>
    /// Categorias que não vão para o servidor: os logs internos do próprio canal (SignalR/HTTP) falham
    /// justamente quando não há conexão, e enviá-los geraria ciclos. As falhas relevantes já são
    /// registradas pelo AgenteRuntime com contexto.
    /// </summary>
    private static readonly string[] CategoriasIgnoradas =
        ["Microsoft.AspNetCore.SignalR", "Microsoft.AspNetCore.Http.Connections", "System.Net.Http"];

    public ILogger CreateLogger(string categoria) =>
        CategoriasIgnoradas.Any(c => categoria.StartsWith(c, StringComparison.Ordinal))
            ? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance
            : new RemotoLogger(fila, tempo, categoria);

    public void Dispose()
    {
    }

    private sealed class RemotoLogger(FilaLogsRemotos fila, TimeProvider tempo, string categoria) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var mensagem = formatter(state, exception);
            if (exception is not null)
            {
                // Só tipo e mensagem: a pilha completa fica no arquivo local.
                mensagem += $" [{exception.GetType().Name}: {exception.Message}]";
            }

            var nivel = logLevel switch
            {
                LogLevel.Warning => "WARNING",
                LogLevel.Error => "ERROR",
                _ => "CRITICAL"
            };

            fila.Enfileirar(new LogAgenteEntrada(nivel, categoria, mensagem, tempo.GetUtcNow()));
        }
    }
}
