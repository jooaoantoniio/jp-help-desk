namespace JpHelpDesk.Api.Models;

/// <summary>Limites da transferência de arquivos (os mesmos do agente: HelpDesk.Agent.Core.Contratos.LimitesArquivos).</summary>
public static class LimitesArquivos
{
    /// <summary>100 MB por arquivo, nos dois sentidos.</summary>
    public const long MaximoBytes = 100L * 1024 * 1024;

    /// <summary>256 KB por bloco: em JSON (base64) fica abaixo do limite de 512 KB do hub dos agentes.</summary>
    public const int TamanhoBloco = 256 * 1024;

    public const int MaximoItensPasta = 2000;
    public const int MaximoCaracteresCaminho = 1024;
    public const int MaximoCaracteresNome = 255;

    /// <summary>Espera pela lista de uma pasta e pela abertura de um arquivo.</summary>
    public static readonly TimeSpan EsperaAbertura = TimeSpan.FromSeconds(20);

    /// <summary>Espera por um bloco (lido ou gravado).</summary>
    public static readonly TimeSpan EsperaBloco = TimeSpan.FromSeconds(30);

    /// <summary>Espera pela conclusão de uma gravação (grava tudo no disco antes de responder).</summary>
    public static readonly TimeSpan EsperaConclusao = TimeSpan.FromSeconds(60);
}
