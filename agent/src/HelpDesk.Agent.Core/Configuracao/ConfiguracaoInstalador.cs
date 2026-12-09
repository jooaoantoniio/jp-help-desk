using HelpDesk.Agent.Core.Armazenamento;

namespace HelpDesk.Agent.Core.Configuracao;

/// <summary>Valores informados no instalador (SERVIDOR_URL e TOKEN_REGISTRO).</summary>
public record DadosInstalador(string? ServidorUrl, string? TokenRegistro);

/// <summary>
/// Grava no agent.json o que o instalador recebeu. Chamado pelo MSI (<c>JpHelpDesk.Agent.exe configurar</c>)
/// antes de iniciar o serviço (ADR-012).
/// </summary>
public static class ConfiguracaoInstalador
{
    /// <remarks>
    /// <para>Reinstalação só com o token mantém o endereço atual; só com o endereço, mantém um token ainda pendente.
    /// Um endereço novo faz o runtime registrar o computador de novo.</para>
    /// <para>O endereço é validado aqui (https obrigatório) para a instalação falhar já, com o motivo,
    /// em vez de deixar um agente instalado que nunca conecta.</para>
    /// </remarks>
    /// <exception cref="ConfiguracaoInvalidaException">Nada informado, endereço ausente ou inseguro.</exception>
    public static void Aplicar(DadosInstalador dados, string caminhoConfiguracao, bool permitirHttpLocal)
    {
        var servidor = Normalizar(dados.ServidorUrl);
        var token = Normalizar(dados.TokenRegistro);
        if (servidor is null && token is null)
        {
            throw new ConfiguracaoInvalidaException("Informe o endereço do servidor e/ou o token de instalação.");
        }

        ConfiguracaoAgente? atual = null;
        if (File.Exists(caminhoConfiguracao))
        {
            try
            {
                atual = new ArquivoConfiguracao(caminhoConfiguracao).Ler();
            }
            catch (ConfiguracaoInvalidaException)
            {
                // Arquivo corrompido: vale o que o instalador recebeu.
            }
        }

        var servidorFinal = servidor ?? atual?.ServidorUrl
            ?? throw new ConfiguracaoInvalidaException("Informe o endereço do servidor (SERVIDOR_URL) junto com o token.");
        ValidadorServidor.Validar(servidorFinal, permitirHttpLocal);

        ArquivoJson.GravarAtomico(caminhoConfiguracao, new ConfiguracaoAgente(servidorFinal, token ?? atual?.TokenRegistro));
    }

    private static string? Normalizar(string? valor) => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
}
