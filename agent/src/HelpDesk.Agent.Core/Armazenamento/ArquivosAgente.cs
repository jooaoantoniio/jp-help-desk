using System.Text.Json;
using HelpDesk.Agent.Core.Configuracao;

namespace HelpDesk.Agent.Core.Armazenamento;

/// <summary>Origem da configuração (arquivo em produção; memória nos testes).</summary>
public interface IFonteConfiguracao
{
    /// <exception cref="ConfiguracaoInvalidaException">Arquivo ausente ou ilegível.</exception>
    ConfiguracaoAgente Ler();

    /// <summary>Apaga o token de instalação depois do registro: ele não deve ficar em disco.</summary>
    void RemoverTokenRegistro();
}

/// <summary>Estado persistente do agente. O ID do dispositivo não é segredo (a credencial é a chave privada).</summary>
public record EstadoAgente(Guid DispositivoId, string ServidorUrl, DateTimeOffset RegistradoEm);

public interface IRepositorioEstado
{
    EstadoAgente? Ler();
    void Salvar(EstadoAgente estado);
    void Apagar();
}

/// <summary>agent.json na pasta de dados.</summary>
public sealed class ArquivoConfiguracao(string caminho) : IFonteConfiguracao
{
    public const string NomeArquivo = "agent.json";

    public ConfiguracaoAgente Ler()
    {
        if (!File.Exists(caminho))
        {
            throw new ConfiguracaoInvalidaException($"Arquivo de configuração não encontrado: {caminho}");
        }

        try
        {
            return JsonSerializer.Deserialize<ConfiguracaoAgente>(File.ReadAllText(caminho), ArquivoJson.Opcoes)
                ?? throw new ConfiguracaoInvalidaException($"Arquivo de configuração vazio: {caminho}");
        }
        catch (JsonException e)
        {
            throw new ConfiguracaoInvalidaException($"Arquivo de configuração inválido ({caminho}): {e.Message}");
        }
    }

    public void RemoverTokenRegistro()
    {
        var atual = Ler();
        if (atual.TokenRegistro is not null)
        {
            ArquivoJson.GravarAtomico(caminho, atual with { TokenRegistro = null });
        }
    }
}

/// <summary>estado.json na pasta de dados.</summary>
public sealed class ArquivoEstado(string caminho) : IRepositorioEstado
{
    public const string NomeArquivo = "estado.json";

    public EstadoAgente? Ler()
    {
        if (!File.Exists(caminho))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<EstadoAgente>(File.ReadAllText(caminho), ArquivoJson.Opcoes);
        }
        catch (JsonException)
        {
            return null; // corrompido: o agente se registra de novo (precisa de um novo token)
        }
    }

    public void Salvar(EstadoAgente estado) => ArquivoJson.GravarAtomico(caminho, estado);

    public void Apagar() => File.Delete(caminho);
}

internal static class ArquivoJson
{
    public static readonly JsonSerializerOptions Opcoes = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>Grava num arquivo temporário e troca de uma vez: queda de energia não deixa JSON pela metade.</summary>
    public static void GravarAtomico<T>(string caminho, T conteudo)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        var temporario = caminho + ".tmp";
        File.WriteAllText(temporario, JsonSerializer.Serialize(conteudo, Opcoes));
        File.Move(temporario, caminho, overwrite: true);
    }
}
