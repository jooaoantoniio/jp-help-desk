using HelpDesk.Agent.Core.Contratos;

namespace HelpDesk.Agent.Core.Sistema;

/// <summary>Resultado de uma ação em processo ou serviço, com a mensagem que o técnico vai ler.</summary>
public record ResultadoGerenciamento(bool Sucesso, string Mensagem, string? EstadoServico = null);

/// <summary>
/// Processos e serviços do Windows (Fase 5, parte 5a — ADR-020). Implementado em HelpDesk.Agent.Management;
/// nos testes do runtime, um falso. As chamadas bloqueiam (até ~1 s para listar processos, até 60 s para reiniciar
/// um serviço): quem chama roda em segundo plano.
/// </summary>
public interface IGerenciadorSistema
{
    /// <summary>Processos com CPU medida em ~1 s.</summary>
    IReadOnlyList<ProcessoAgente> ListarProcessos(CancellationToken ct);

    IReadOnlyList<ServicoAgente> ListarServicos();

    /// <summary>
    /// Encerra o processo se ele ainda é o que o técnico viu (mesmo nome e, se informada, mesma hora de início) e não é
    /// protegido (processos críticos do Windows e o próprio agente).
    /// </summary>
    ResultadoGerenciamento EncerrarProcesso(int pid, string nome, DateTimeOffset? iniciadoEm);

    /// <param name="acao"><see cref="AcoesGerenciamento.IniciarServico"/>, <see cref="AcoesGerenciamento.PararServico"/> ou
    /// <see cref="AcoesGerenciamento.ReiniciarServico"/>.</param>
    ResultadoGerenciamento AlterarServico(string nome, string acao);
}
