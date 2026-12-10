using System.Security.Cryptography;
using HelpDesk.Agent.Communication;
using HelpDesk.Agent.Core.Armazenamento;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Identidade;
using HelpDesk.Agent.Core.Sistema;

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
