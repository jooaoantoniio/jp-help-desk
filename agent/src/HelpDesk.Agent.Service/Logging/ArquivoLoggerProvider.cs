using System.Text;

namespace HelpDesk.Agent.Service.Logging;

/// <summary>
/// Log local em arquivo texto: um arquivo por dia (agent-AAAAMMDD.log), novo arquivo a cada 10 MB,
/// retenção de 14 dias. Fica na pasta de dados (ACL SYSTEM/Administradores).
/// Implementação própria e pequena para não trazer dependência externa ao serviço.
/// </summary>
public sealed class ArquivoLoggerProvider : ILoggerProvider
{
    public const long TamanhoMaximoBytes = 10 * 1024 * 1024;
    public const int DiasRetencao = 14;

    private readonly string _diretorio;
    private readonly TimeProvider _tempo;
    private readonly LogLevel _nivelMinimo;
    private readonly Lock _trava = new();
    private StreamWriter? _escritor;
    private string? _arquivoAtual;
    private DateOnly _diaAtual;

    public ArquivoLoggerProvider(string diretorio, TimeProvider tempo, LogLevel nivelMinimo = LogLevel.Information)
    {
        _diretorio = diretorio;
        _tempo = tempo;
        _nivelMinimo = nivelMinimo;
        Directory.CreateDirectory(diretorio);
    }

    public ILogger CreateLogger(string categoria) => new ArquivoLogger(this, categoria);

    internal void Escrever(LogLevel nivel, string categoria, string mensagem, Exception? excecao)
    {
        var agora = _tempo.GetUtcNow();
        var linha = new StringBuilder()
            .Append(agora.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"))
            .Append(" [").Append(Abreviar(nivel)).Append("] ")
            .Append(categoria).Append(": ")
            .Append(mensagem);
        if (excecao is not null)
        {
            linha.AppendLine().Append(excecao);
        }

        lock (_trava)
        {
            try
            {
                GarantirArquivo(agora, linha.Length);
                _escritor!.WriteLine(linha.ToString());
            }
            catch (IOException)
            {
                // Disco cheio/arquivo bloqueado: perder uma linha de log é melhor que derrubar o serviço.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private void GarantirArquivo(DateTimeOffset agora, int tamanhoLinha)
    {
        var dia = DateOnly.FromDateTime(agora.UtcDateTime);
        var precisaTrocar = _escritor is null
            || dia != _diaAtual
            || _escritor.BaseStream.Length + tamanhoLinha > TamanhoMaximoBytes;

        if (!precisaTrocar)
        {
            return;
        }

        _escritor?.Dispose();

        if (dia != _diaAtual)
        {
            _diaAtual = dia;
            ApagarAntigos(agora);
        }

        _arquivoAtual = ProximoArquivo(dia);
        // UTF-8 com BOM: o Get-Content do Windows PowerShell 5.1 (ferramenta comum de quem administra
        // servidores) lê arquivo sem BOM como ANSI e estraga os acentos. O BOM só é escrito em arquivo novo.
        _escritor = new StreamWriter(new FileStream(_arquivoAtual, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(true))
        {
            AutoFlush = true
        };
    }

    /// <summary>agent-20261209.log; se já passou do limite, agent-20261209_1.log, _2...</summary>
    private string ProximoArquivo(DateOnly dia)
    {
        for (var parte = 0; ; parte++)
        {
            var nome = parte == 0 ? $"agent-{dia:yyyyMMdd}.log" : $"agent-{dia:yyyyMMdd}_{parte}.log";
            var caminho = Path.Combine(_diretorio, nome);
            if (!File.Exists(caminho) || new FileInfo(caminho).Length < TamanhoMaximoBytes)
            {
                return caminho;
            }
        }
    }

    private void ApagarAntigos(DateTimeOffset agora)
    {
        foreach (var arquivo in Directory.EnumerateFiles(_diretorio, "agent-*.log"))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(arquivo) < agora.UtcDateTime.AddDays(-DiasRetencao))
                {
                    File.Delete(arquivo);
                }
            }
            catch (IOException)
            {
            }
        }
    }

    private static string Abreviar(LogLevel nivel) => nivel switch
    {
        LogLevel.Trace => "TRC",
        LogLevel.Debug => "DBG",
        LogLevel.Information => "INF",
        LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR",
        _ => "CRT"
    };

    public void Dispose()
    {
        lock (_trava)
        {
            _escritor?.Dispose();
            _escritor = null;
        }
    }

    private sealed class ArquivoLogger(ArquivoLoggerProvider provedor, string categoria) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= provedor._nivelMinimo && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                provedor.Escrever(logLevel, categoria, formatter(state, exception), exception);
            }
        }
    }
}
