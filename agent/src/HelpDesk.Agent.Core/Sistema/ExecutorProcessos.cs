namespace HelpDesk.Agent.Core.Sistema;

/// <summary>De qual saída do processo veio o texto.</summary>
public enum FluxoProcesso
{
    Saida,
    Erro
}

/// <param name="Shell">ShellsComando.PowerShell ou ShellsComando.Cmd.</param>
public record PedidoProcesso(string Shell, string Comando);

/// <summary>
/// Executa um comando de PowerShell/CMD como processo filho (implementação Windows em HelpDesk.Agent.Diagnostics).
/// </summary>
public interface IExecutorProcessos
{
    /// <param name="aoReceber">Chamado com cada pedaço de texto assim que chega (de outras threads).</param>
    /// <param name="cancelamento">Encerra o processo e tudo o que ele abriu; o método só retorna depois disso.</param>
    /// <returns>Código de saída, ou null se o processo foi encerrado pelo cancelamento.</returns>
    /// <exception cref="FalhaInicioProcessoException">O processo não pôde ser iniciado.</exception>
    Task<int?> ExecutarAsync(PedidoProcesso pedido, Action<FluxoProcesso, string> aoReceber, CancellationToken cancelamento);
}

public class FalhaInicioProcessoException(string message, Exception? inner = null) : Exception(message, inner);
