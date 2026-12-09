namespace HelpDesk.Agent.Communication;

/// <summary>
/// Espera entre tentativas: exponencial (1 s, 2 s, 4 s… até o máximo) com variação aleatória de ±20%.
/// A variação evita que centenas de agentes reconectem no mesmo segundo depois que o servidor volta
/// ("thundering herd").
/// </summary>
public static class PoliticaReconexao
{
    private const double Variacao = 0.2;

    /// <param name="tentativa">0 para a primeira nova tentativa.</param>
    /// <param name="inicialSegundos">Atraso da primeira tentativa.</param>
    /// <param name="maximoSegundos">Teto do atraso.</param>
    /// <param name="sorteio">Número em [0, 1) — injetável para testes.</param>
    public static TimeSpan Atraso(int tentativa, double inicialSegundos, double maximoSegundos, Func<double>? sorteio = null)
    {
        var expoente = Math.Min(Math.Max(tentativa, 0), 30); // evita overflow em 2^n
        var baseSegundos = Math.Min(maximoSegundos, inicialSegundos * Math.Pow(2, expoente));
        var fator = 1 + Variacao * (2 * (sorteio ?? Random.Shared.NextDouble)() - 1);
        return TimeSpan.FromSeconds(Math.Min(maximoSegundos, baseSegundos * fator));
    }
}
