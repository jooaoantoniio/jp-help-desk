using System.Collections.Concurrent;
using JpHelpDesk.Api.Exceptions;

namespace JpHelpDesk.Api.Services.Agentes;

/// <summary>
/// Pedidos ao agente que esperam resposta (Fase 5 — ADR-020): o servidor manda uma mensagem com um ID e o agente
/// responde chamando um método do hub com o mesmo ID. Só o dispositivo que recebeu o pedido pode respondê-lo.
/// </summary>
/// <remarks>Singleton em memória, como <see cref="ConexoesAgentes"/>: vale para uma instância da API.</remarks>
public class PedidosAgente
{
    /// <summary>Pedidos simultâneos por dispositivo (protege o agente e a memória do servidor).</summary>
    public const int MaximoPorDispositivo = 4;

    private readonly ConcurrentDictionary<Guid, Pendente> _pendentes = new();

    private sealed record Pendente(Guid DispositivoId, string ConexaoId, Type Tipo, TaskCompletionSource<object> Resposta);

    /// <summary>Abre um pedido e devolve o ID a mandar ao agente.</summary>
    /// <exception cref="ConflitoException">Pedidos demais para este dispositivo.</exception>
    public Guid Abrir<T>(Guid dispositivoId, string conexaoId) where T : class
    {
        if (_pendentes.Values.Count(p => p.DispositivoId == dispositivoId) >= MaximoPorDispositivo)
        {
            throw new ConflitoException("Há pedidos demais em andamento para este computador. Aguarde alguns segundos.");
        }

        var id = Guid.CreateVersion7();
        _pendentes[id] = new Pendente(dispositivoId, conexaoId, typeof(T),
            new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously));
        return id;
    }

    /// <summary>Espera a resposta. Sem resposta no tempo: <see cref="SemRespostaDoAgenteException"/>.</summary>
    public async Task<T> EsperarAsync<T>(Guid pedidoId, TimeSpan limite, CancellationToken cancellationToken) where T : class
    {
        if (!_pendentes.TryGetValue(pedidoId, out var pendente))
        {
            throw new InvalidOperationException("Pedido desconhecido.");
        }

        try
        {
            return (T)await pendente.Resposta.Task.WaitAsync(limite, cancellationToken);
        }
        catch (TimeoutException)
        {
            throw new SemRespostaDoAgenteException($"O computador não respondeu em {limite.TotalSeconds:F0} s.");
        }
        finally
        {
            _pendentes.TryRemove(pedidoId, out _);
        }
    }

    /// <summary>Resposta do agente. false = pedido desconhecido, já respondido, de outro dispositivo ou de outro tipo.</summary>
    public bool Responder<T>(Guid dispositivoId, Guid pedidoId, T resposta) where T : class
    {
        if (!_pendentes.TryGetValue(pedidoId, out var pendente)
            || pendente.DispositivoId != dispositivoId
            || pendente.Tipo != typeof(T))
        {
            return false;
        }

        return pendente.Resposta.TrySetResult(resposta);
    }

    /// <summary>A conexão caiu: os pedidos mandados por ela não vão ter resposta.</summary>
    public void FalharDaConexao(string conexaoId)
    {
        foreach (var pendente in _pendentes.Values.Where(p => p.ConexaoId == conexaoId))
        {
            pendente.Resposta.TrySetException(new ConflitoException("O computador desconectou antes de responder."));
        }
    }

    /// <summary>O pedido não chegou ao agente: quem espera recebe um 409 com o motivo.</summary>
    public void Desistir(Guid pedidoId, string motivo)
    {
        if (_pendentes.TryGetValue(pedidoId, out var pendente))
        {
            pendente.Resposta.TrySetException(new ConflitoException(motivo));
        }
    }

    /// <summary>Pedidos em aberto (testes e diagnóstico).</summary>
    public int Abertos => _pendentes.Count;
}
