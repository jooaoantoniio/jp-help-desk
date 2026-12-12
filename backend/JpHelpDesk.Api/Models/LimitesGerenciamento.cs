namespace JpHelpDesk.Api.Models;

/// <summary>Limites de processos e serviços (os mesmos do agente: HelpDesk.Agent.Core.Contratos.LimitesGerenciamento).</summary>
public static class LimitesGerenciamento
{
    public const int MaximoProcessos = 2000;
    public const int MaximoServicos = 1000;
    public const int MaximoCaracteresNome = 256;

    /// <summary>Espera pela resposta de uma lista (a de processos mede a CPU por ~1 s).</summary>
    public static readonly TimeSpan EsperaLista = TimeSpan.FromSeconds(20);

    /// <summary>Espera pela resposta de uma ação: reiniciar um serviço pode levar até 2 × 30 s no agente.</summary>
    public static readonly TimeSpan EsperaAcao = TimeSpan.FromSeconds(75);
}
