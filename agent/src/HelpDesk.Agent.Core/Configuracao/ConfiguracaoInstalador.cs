using HelpDesk.Agent.Core.Armazenamento;

namespace HelpDesk.Agent.Core.Configuracao;

/// <summary>
/// Valores informados no instalador (SERVIDOR_URL, TOKEN_REGISTRO, TERMINAL_REMOTO, ACESSO_NAO_ASSISTIDO e
/// GERENCIAMENTO_REMOTO e TRANSFERENCIA_ARQUIVOS).
/// </summary>
/// <param name="TerminalRemoto">null = não informado (mantém o valor atual; numa instalação nova, desligado).</param>
/// <param name="AcessoNaoAssistido">null = não informado (mantém o valor atual; numa instalação nova, desligado).</param>
/// <param name="GerenciamentoRemoto">null = não informado (mantém o valor atual; numa instalação nova, desligado).</param>
/// <param name="TransferenciaArquivos">Mesma regra de <paramref name="GerenciamentoRemoto"/>.</param>
public record DadosInstalador(
    string? ServidorUrl,
    string? TokenRegistro,
    bool? TerminalRemoto = null,
    bool? AcessoNaoAssistido = null,
    bool? GerenciamentoRemoto = null,
    bool? TransferenciaArquivos = null);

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
    /// <para>Só uma trava (TERMINAL_REMOTO, ACESSO_NAO_ASSISTIDO, GERENCIAMENTO_REMOTO ou TRANSFERENCIA_ARQUIVOS: atualização que liga/desliga uma trava) também é aceito, desde
    /// que já exista configuração.</para>
    /// </remarks>
    /// <exception cref="ConfiguracaoInvalidaException">Nada informado, endereço ausente ou inseguro.</exception>
    public static void Aplicar(DadosInstalador dados, string caminhoConfiguracao, bool permitirHttpLocal)
    {
        var servidor = Normalizar(dados.ServidorUrl);
        var token = Normalizar(dados.TokenRegistro);
        if (servidor is null && token is null && dados.TerminalRemoto is null && dados.AcessoNaoAssistido is null
            && dados.GerenciamentoRemoto is null && dados.TransferenciaArquivos is null)
        {
            throw new ConfiguracaoInvalidaException("Informe o endereço do servidor e/ou o token de instalação.");
        }

        var atual = LerSeExistir(caminhoConfiguracao);

        var servidorFinal = servidor ?? atual?.ServidorUrl
            ?? throw new ConfiguracaoInvalidaException("Informe o endereço do servidor (SERVIDOR_URL) junto com o token.");
        ValidadorServidor.Validar(servidorFinal, permitirHttpLocal);

        ArquivoJson.GravarAtomico(caminhoConfiguracao, new ConfiguracaoAgente(
            servidorFinal,
            token ?? atual?.TokenRegistro,
            dados.TerminalRemoto ?? atual?.TerminalRemoto ?? false,
            dados.AcessoNaoAssistido ?? atual?.AcessoNaoAssistido ?? false,
            dados.GerenciamentoRemoto ?? atual?.GerenciamentoRemoto ?? false,
            dados.TransferenciaArquivos ?? atual?.TransferenciaArquivos ?? false));
    }

    /// <summary>Liga/desliga o terminal remoto numa instalação existente (comando <c>terminal-remoto</c>).</summary>
    /// <exception cref="ConfiguracaoInvalidaException">Agente não configurado.</exception>
    public static void DefinirTerminalRemoto(string caminhoConfiguracao, bool habilitado)
    {
        var atual = LerSeExistir(caminhoConfiguracao)
            ?? throw new ConfiguracaoInvalidaException($"Agente não configurado ({caminhoConfiguracao}). Instale-o antes.");
        ArquivoJson.GravarAtomico(caminhoConfiguracao, atual with { TerminalRemoto = habilitado });
    }

    /// <summary>Liga/desliga o acesso não assistido numa instalação existente (comando <c>acesso-nao-assistido</c>).</summary>
    /// <exception cref="ConfiguracaoInvalidaException">Agente não configurado.</exception>
    public static void DefinirAcessoNaoAssistido(string caminhoConfiguracao, bool habilitado)
    {
        var atual = LerSeExistir(caminhoConfiguracao)
            ?? throw new ConfiguracaoInvalidaException($"Agente não configurado ({caminhoConfiguracao}). Instale-o antes.");
        ArquivoJson.GravarAtomico(caminhoConfiguracao, atual with { AcessoNaoAssistido = habilitado });
    }

    /// <summary>Liga/desliga a transferência de arquivos numa instalação existente (comando <c>transferencia-arquivos</c>).</summary>
    /// <exception cref="ConfiguracaoInvalidaException">Agente não configurado.</exception>
    public static void DefinirTransferenciaArquivos(string caminhoConfiguracao, bool habilitado)
    {
        var atual = LerSeExistir(caminhoConfiguracao)
            ?? throw new ConfiguracaoInvalidaException($"Agente não configurado ({caminhoConfiguracao}). Instale-o antes.");
        ArquivoJson.GravarAtomico(caminhoConfiguracao, atual with { TransferenciaArquivos = habilitado });
    }

    /// <summary>Liga/desliga as ações em processos e serviços numa instalação existente (comando <c>gerenciamento-remoto</c>).</summary>
    /// <exception cref="ConfiguracaoInvalidaException">Agente não configurado.</exception>
    public static void DefinirGerenciamentoRemoto(string caminhoConfiguracao, bool habilitado)
    {
        var atual = LerSeExistir(caminhoConfiguracao)
            ?? throw new ConfiguracaoInvalidaException($"Agente não configurado ({caminhoConfiguracao}). Instale-o antes.");
        ArquivoJson.GravarAtomico(caminhoConfiguracao, atual with { GerenciamentoRemoto = habilitado });
    }

    private static ConfiguracaoAgente? LerSeExistir(string caminhoConfiguracao)
    {
        if (!File.Exists(caminhoConfiguracao))
        {
            return null;
        }

        try
        {
            return new ArquivoConfiguracao(caminhoConfiguracao).Ler();
        }
        catch (ConfiguracaoInvalidaException)
        {
            return null; // arquivo corrompido: vale o que o instalador recebeu
        }
    }

    private static string? Normalizar(string? valor) => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
}
