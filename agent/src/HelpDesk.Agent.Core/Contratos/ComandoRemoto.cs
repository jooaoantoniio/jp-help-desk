namespace HelpDesk.Agent.Core.Contratos;

/// <summary>
/// Mensagem "ExecutarComando" do servidor (espelha ComandoParaAgente no backend).
/// </summary>
/// <param name="Shell"><see cref="ShellsComando.PowerShell"/> ou <see cref="ShellsComando.Cmd"/>.</param>
public record ComandoRemotoAgente(Guid ComandoId, string Shell, string Comando, int TimeoutSegundos);

/// <summary>Trecho de saída enviado durante a execução.</summary>
/// <param name="Fluxo"><see cref="FluxosSaida.Saida"/> (stdout) ou <see cref="FluxosSaida.Erro"/> (stderr).</param>
public record SaidaComandoAgente(Guid ComandoId, int Sequencia, string Fluxo, string Texto);

/// <summary>Fim do comando.</summary>
/// <param name="Status">Um de <see cref="StatusFinalComando"/>.</param>
/// <param name="CodigoSaida">Só quando o processo terminou sozinho.</param>
public record FinalizacaoComandoAgente(Guid ComandoId, string Status, int? CodigoSaida, bool SaidaTruncada, string? Mensagem);

public static class ShellsComando
{
    public const string PowerShell = "POWERSHELL";
    public const string Cmd = "CMD";
}

public static class FluxosSaida
{
    public const string Saida = "SAIDA";
    public const string Erro = "ERRO";
}

public static class StatusFinalComando
{
    public const string Concluido = "CONCLUIDO";
    public const string Falhou = "FALHOU";
    public const string TempoEsgotado = "TEMPO_ESGOTADO";
    public const string Cancelado = "CANCELADO";
    public const string Recusado = "RECUSADO";
}

/// <summary>Limites do terminal remoto (os mesmos do backend: JpHelpDesk.Api.Models.LimitesComando).</summary>
public static class LimitesComando
{
    public const int MaximoCaracteresComando = 8000;
    public const int TimeoutMinimoSegundos = 5;
    public const int TimeoutMaximoSegundos = 600;
    public const int MaximoCaracteresSaida = 1024 * 1024;
    public const int MaximoCaracteresPorTrecho = 8000;
}
