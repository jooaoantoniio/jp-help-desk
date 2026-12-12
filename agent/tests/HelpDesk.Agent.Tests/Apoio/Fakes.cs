using System.Security.Cryptography;
using HelpDesk.Agent.Communication;
using HelpDesk.Agent.Core.Armazenamento;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Identidade;
using HelpDesk.Agent.Core.Sistema;
using HelpDesk.Agent.SessionHelper.Entrada;
using HelpDesk.Agent.SessionHelper.Ipc;

namespace HelpDesk.Agent.Tests;

/// <summary>Chave em memória (os testes do CNG real estão em ProvedorChaveCngTests).</summary>
internal sealed class ChaveDeTeste : IChaveAgente
{
    private readonly ECDsa _ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public byte[] ChavePublica => _ecdsa.ExportSubjectPublicKeyInfo();

    public byte[] Assinar(byte[] dados) => _ecdsa.SignData(dados, HashAlgorithmName.SHA256);

    public bool Verificar(byte[] dados, byte[] assinatura) => _ecdsa.VerifyData(dados, assinatura, HashAlgorithmName.SHA256);

    public void Dispose() => _ecdsa.Dispose();
}

internal sealed class ProvedorChaveDeTeste : IProvedorChave
{
    public int Criadas { get; private set; }
    private bool _existe;

    public bool Existe() => _existe;

    public IChaveAgente ObterOuCriar()
    {
        if (!_existe)
        {
            Criadas++;
        }

        _existe = true;
        return new ChaveDeTeste();
    }

    public void Excluir() => _existe = false;
}

internal sealed class ConfiguracaoEmMemoria(string servidor, string? token) : IFonteConfiguracao
{
    public ConfiguracaoAgente Atual { get; set; } = new(servidor, token);

    public ConfiguracaoAgente Ler() => Atual;

    public void RemoverTokenRegistro() => Atual = Atual with { TokenRegistro = null };
}

internal sealed class EstadoEmMemoria : IRepositorioEstado
{
    public EstadoAgente? Atual { get; set; }

    public EstadoAgente? Ler() => Atual;

    public void Salvar(EstadoAgente estado) => Atual = estado;

    public void Apagar() => Atual = null;
}

internal sealed class ColetorInventarioDeTeste : IColetorInventario
{
    public int Coletas;

    public InventarioAgente Coletar()
    {
        Interlocked.Increment(ref Coletas);
        return new InventarioAgente(DateTimeOffset.UtcNow,
            new HardwareInventario("Fabricante", "Modelo", "SN1", "CPU", 4, 8, 8L << 30), [], [], [], [], []);
    }
}

internal sealed class SistemaDeTeste : IInformacoesSistema
{
    public IdentificacaoAgente Obter() =>
        new("PC-TESTE", "empresa.local", "Microsoft Windows 11 Pro", "10.0.26100.1", "Client", "X64", "1.0.0");
}

/// <summary>Processo falso: o teste decide o que ele escreve, quanto demora e o código de saída.</summary>
internal sealed class ExecutorDeTeste(Func<PedidoProcesso, Action<FluxoProcesso, string>, CancellationToken, Task<int?>>? comportamento = null)
    : IExecutorProcessos
{
    public List<PedidoProcesso> Pedidos { get; } = [];

    public Task<int?> ExecutarAsync(PedidoProcesso pedido, Action<FluxoProcesso, string> aoReceber, CancellationToken cancelamento)
    {
        lock (Pedidos)
        {
            Pedidos.Add(pedido);
        }

        return comportamento?.Invoke(pedido, aoReceber, cancelamento) ?? Task.FromResult<int?>(0);
    }

    /// <summary>Roda até ser cancelado (como "ping -t"): devolve null, igual ao executor real.</summary>
    public static async Task<int?> AteCancelar(CancellationToken cancelamento)
    {
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancelamento);
        }
        catch (OperationCanceledException)
        {
        }

        return null;
    }
}

/// <summary>Servidor falso do terminal: guarda o que o agente enviou.</summary>
internal sealed class CanalComandosDeTeste : ICanalComandos
{
    private readonly TaskCompletionSource<FinalizacaoComandoAgente> _fim = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool AceitarInicio { get; set; } = true;
    public bool FalharSaida { get; set; }
    public List<Guid> Iniciados { get; } = [];
    public List<SaidaComandoAgente> Saidas { get; } = [];
    public List<FinalizacaoComandoAgente> Finalizacoes { get; } = [];

    public Task<FinalizacaoComandoAgente> Fim => _fim.Task;

    public string Texto(string fluxo) => string.Concat(Saidas.Where(s => s.Fluxo == fluxo).Select(s => s.Texto));

    public Task<bool> IniciarAsync(Guid comandoId, CancellationToken ct)
    {
        Iniciados.Add(comandoId);
        return Task.FromResult(AceitarInicio);
    }

    public Task EnviarSaidaAsync(SaidaComandoAgente saida, CancellationToken ct)
    {
        if (FalharSaida)
        {
            throw new IOException("canal caiu");
        }

        lock (Saidas)
        {
            Saidas.Add(saida);
        }

        return Task.CompletedTask;
    }

    public Task FinalizarAsync(FinalizacaoComandoAgente finalizacao, CancellationToken ct)
    {
        lock (Finalizacoes)
        {
            Finalizacoes.Add(finalizacao);
        }

        _fim.TrySetResult(finalizacao);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Relógio cujos timers só disparam quando o teste manda (<see cref="DispararTimers"/>): testa o timeout do terminal
/// sem esperar o tempo de verdade.
/// </summary>
internal sealed class RelogioManual : TimeProvider
{
    private readonly List<TimerManual> _timers = [];

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new TimerManual(callback, state);
        lock (_timers)
        {
            _timers.Add(timer);
        }

        return timer;
    }

    public void DispararTimers()
    {
        TimerManual[] timers;
        lock (_timers)
        {
            timers = [.. _timers];
        }

        foreach (var timer in timers)
        {
            timer.Disparar();
        }
    }

    private sealed class TimerManual(TimerCallback callback, object? state) : ITimer
    {
        private bool _desligado;

        public void Disparar()
        {
            if (!_desligado)
            {
                callback(state);
            }
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => !_desligado;

        public void Dispose() => _desligado = true;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>Espera uma condição ficar verdadeira (eventos de outras threads), com limite.</summary>
internal static class Esperar
{
    public static async Task AteAsync(Func<bool> condicao, TimeSpan limite)
    {
        var fim = DateTime.UtcNow + limite;
        while (!condicao())
        {
            if (DateTime.UtcNow > fim)
            {
                throw new TimeoutException($"Condição não ficou verdadeira em {limite.TotalSeconds} s.");
            }
            await Task.Delay(20);
        }
    }
}

/// <summary>Acesso remoto que só registra o que recebeu (os testes do runtime não abrem helper nem WebRTC).</summary>
internal sealed class AcessoRemotoDeTeste : IAcessoRemoto
{
    public System.Collections.Concurrent.ConcurrentQueue<object> Recebidos { get; } = new();

    public void Receber(SessaoRemotaAgente sessao, ICanalSessoes canal, CancellationToken conexao) => Recebidos.Enqueue(sessao);

    public void ReceberSinal(SinalSessaoRemota sinal) => Recebidos.Enqueue(sinal);

    public void Encerrar(Guid sessaoId) => Recebidos.Enqueue(sessaoId);

    public Task AguardarAsync() => Task.CompletedTask;
}

/// <summary>Canal de sessões que guarda as atualizações e sinais enviados ao "servidor".</summary>
internal sealed class CanalSessoesDeTeste : ICanalSessoes
{
    public System.Collections.Concurrent.ConcurrentQueue<AtualizacaoSessaoAgente> Atualizacoes { get; } = new();
    public System.Collections.Concurrent.ConcurrentQueue<SinalSessaoRemota> Sinais { get; } = new();

    public Task AtualizarAsync(AtualizacaoSessaoAgente atualizacao, CancellationToken ct)
    {
        Atualizacoes.Enqueue(atualizacao);
        return Task.CompletedTask;
    }

    public Task EnviarSinalAsync(SinalSessaoRemota sinal, CancellationToken ct)
    {
        Sinais.Enqueue(sinal);
        return Task.CompletedTask;
    }

    public IReadOnlyList<string> Status => [.. Atualizacoes.Select(a => a.Status)];
}

/// <summary>Injetor de mouse/teclado falso: registra o que seria digitado ou clicado na máquina.</summary>
public sealed class InjetorDeTeste : IInjetorEntrada
{
    public System.Collections.Concurrent.ConcurrentQueue<EventoEntrada> Aplicados { get; } = new();
    public int Solturas;
    public bool Recusar { get; set; }

    public bool Aplicar(EventoEntrada evento)
    {
        Aplicados.Enqueue(evento);
        return !Recusar;
    }

    public void SoltarTudo() => Interlocked.Increment(ref Solturas);
    public void Dispose() => SoltarTudo();
}

/// <summary>Logger que guarda as mensagens (para conferir avisos de segurança).</summary>
public sealed class LoggerDeTeste : Microsoft.Extensions.Logging.ILogger
{
    public System.Collections.Concurrent.ConcurrentQueue<(Microsoft.Extensions.Logging.LogLevel Nivel, string Texto)> Mensagens { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

    public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state,
        Exception? exception, Func<TState, Exception?, string> formatter) => Mensagens.Enqueue((logLevel, formatter(state, exception)));
}

/// <summary><see cref="LoggerDeTeste"/> para classes que pedem <c>ILogger&lt;T&gt;</c>.</summary>
public sealed class LoggerDeTeste<T> : Microsoft.Extensions.Logging.ILogger<T>
{
    private readonly LoggerDeTeste _interno = new();

    public System.Collections.Concurrent.ConcurrentQueue<(Microsoft.Extensions.Logging.LogLevel Nivel, string Texto)> Mensagens => _interno.Mensagens;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

    public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state,
        Exception? exception, Func<TState, Exception?, string> formatter) => _interno.Log(logLevel, eventId, state, exception, formatter);
}

/// <summary>Processos e serviços falsos: registra as ações pedidas e devolve o resultado programado.</summary>
public sealed class GerenciadorDeTeste : IGerenciadorSistema
{
    public System.Collections.Concurrent.ConcurrentQueue<string> Acoes { get; } = new();
    public IReadOnlyList<ProcessoAgente> Processos { get; set; } =
        [new ProcessoAgente(1234, "notepad.exe", 1, "PC\\ana", 20_000_000, 1.5, DateTimeOffset.Parse("2026-12-12T10:00:00Z"))];
    public IReadOnlyList<ServicoAgente> Servicos { get; set; } =
        [new ServicoAgente("Spooler", "Spooler de Impressão", EstadosServico.EmExecucao, InicializacoesServico.Automatica, true)];
    public ResultadoGerenciamento Resultado { get; set; } = new(true, "Feito.", EstadosServico.Parado);
    public Exception? FalhaLista { get; set; }

    /// <summary>Segura a ação até ser liberado (para testar "uma por vez").</summary>
    public ManualResetEventSlim Liberar { get; } = new(true);

    public IReadOnlyList<ProcessoAgente> ListarProcessos(CancellationToken ct) => FalhaLista is { } e ? throw e : Processos;

    public IReadOnlyList<ServicoAgente> ListarServicos() => FalhaLista is { } e ? throw e : Servicos;

    public ResultadoGerenciamento EncerrarProcesso(int pid, string nome, DateTimeOffset? iniciadoEm)
    {
        Acoes.Enqueue($"{AcoesGerenciamento.EncerrarProcesso} {pid} {nome} {iniciadoEm:O}");
        Liberar.Wait(TimeSpan.FromSeconds(10));
        return Resultado;
    }

    public ResultadoGerenciamento AlterarServico(string nome, string acao)
    {
        Acoes.Enqueue($"{acao} {nome}");
        Liberar.Wait(TimeSpan.FromSeconds(10));
        return Resultado;
    }
}

/// <summary>Canal de gerenciamento que guarda as respostas enviadas ao "servidor".</summary>
public sealed class CanalGerenciamentoDeTeste : HelpDesk.Agent.Communication.ICanalGerenciamento
{
    public System.Collections.Concurrent.ConcurrentQueue<object> Respostas { get; } = new();

    public Task ResponderProcessosAsync(ListaProcessosAgente lista, CancellationToken ct) => Guardar(lista);

    public Task ResponderServicosAsync(ListaServicosAgente lista, CancellationToken ct) => Guardar(lista);

    public Task ResponderAcaoAsync(ResultadoAcaoAgente resultado, CancellationToken ct) => Guardar(resultado);

    private Task Guardar(object resposta)
    {
        Respostas.Enqueue(resposta);
        return Task.CompletedTask;
    }

    public async Task<T> EsperarAsync<T>(Func<T, bool>? filtro = null)
    {
        T? achado = default;
        await Esperar.AteAsync(() =>
        {
            achado = Respostas.OfType<T>().FirstOrDefault(r => filtro?.Invoke(r) ?? true);
            return achado is not null;
        }, TimeSpan.FromSeconds(10));
        return achado!;
    }
}

/// <summary>Arquivos que nunca são usados (testes do runtime que não tratam de arquivos).</summary>
public sealed class ArquivosDeTeste : IArquivosSistema
{
    public IReadOnlyList<ItemPastaAgente> ListarUnidades() => [new ItemPastaAgente(@"C:\", true, null, null)];

    public PastaLida ListarPasta(string caminho, int maximoItens) => new(caminho, [], 0);

    public ArquivoAberto AbrirLeitura(string caminho) =>
        new(new MemoryStream("conteudo"u8.ToArray()), caminho, 8, null);

    public ArquivoAberto CriarParcial(string caminhoFinal, long tamanhoBytes) =>
        new(new MemoryStream(), caminhoFinal, tamanhoBytes, caminhoFinal + ".parcial");

    public string Concluir(ArquivoAberto parcial) => parcial.Caminho;

    public void Descartar(ArquivoAberto parcial) => parcial.Dispose();
}
