using HelpDesk.Agent.Core.Configuracao;

namespace HelpDesk.Agent.Service.Instalacao;

/// <summary>
/// <c>JpHelpDesk.Agent.exe configurar --servidor &lt;url&gt; --token &lt;token&gt; [--terminal-remoto 1|0] [--acesso-nao-assistido 1|0]
/// [--gerenciamento-remoto 1|0] [--transferencia-arquivos 1|0]</c>: chamado pelo MSI
/// (custom action WixSilentExec, como SYSTEM, sem registrar a linha de comando no log).
/// </summary>
/// <remarks>
/// O token aparece só na linha de comando deste processo de SYSTEM, que dura milissegundos; ler a linha de
/// comando de um processo de SYSTEM exige ser administrador — que já pode ler o agent.json.
/// </remarks>
public static class ComandoConfigurar
{
    public const string Comando = "configurar";

    /// <summary>
    /// <c>validar --servidor &lt;url&gt;</c>: roda antes do <c>configurar</c> com WixQuietExec, que registra a saída
    /// no log do MSI — o motivo de uma recusa fica visível (o endereço não é segredo).
    /// </summary>
    public const string ComandoValidar = "validar";

    /// <returns>Código de saída: 0 se o endereço é aceito ou foi omitido (atualização mantém o atual).</returns>
    public static int Validar(IReadOnlyList<string> args, bool permitirHttpLocal, TextWriter saida)
    {
        try
        {
            var servidor = Interpretar(args).ServidorUrl;
            if (string.IsNullOrWhiteSpace(servidor))
            {
                saida.WriteLine("Endereço do servidor não informado: mantém o atual.");
                return 0;
            }

            saida.WriteLine($"Endereço do servidor aceito: {ValidadorServidor.Validar(servidor, permitirHttpLocal)}");
            return 0;
        }
        catch (ConfiguracaoInvalidaException e)
        {
            saida.WriteLine("Instalação recusada: " + e.Message);
            return 1;
        }
    }

    /// <exception cref="ConfiguracaoInvalidaException">Argumento desconhecido ou sem valor.</exception>
    public static DadosInstalador Interpretar(IReadOnlyList<string> args)
    {
        string? servidor = null, token = null;
        bool? terminal = null, naoAssistido = null, gerenciamento = null, transferencia = null;
        for (var i = 1; i < args.Count; i += 2)
        {
            if (i + 1 >= args.Count)
            {
                throw new ConfiguracaoInvalidaException($"Falta o valor de {args[i]}.");
            }

            switch (args[i])
            {
                case "--servidor": servidor = args[i + 1]; break;
                case "--token": token = args[i + 1]; break;
                case "--terminal-remoto": terminal = InterpretarTerminal(args[i + 1]); break;
                case "--acesso-nao-assistido": naoAssistido = InterpretarAcessoNaoAssistido(args[i + 1]); break;
                case "--gerenciamento-remoto": gerenciamento = InterpretarGerenciamentoRemoto(args[i + 1]); break;
                case "--transferencia-arquivos": transferencia = InterpretarTransferenciaArquivos(args[i + 1]); break;
                // Só ecoa nomes de opção: um valor fora de posição poderia ser o token.
                default: throw new ConfiguracaoInvalidaException(args[i].StartsWith("--", StringComparison.Ordinal)
                    ? $"Argumento desconhecido: {args[i]}."
                    : "Argumentos inválidos. Uso: configurar --servidor <url> --token <token> [--terminal-remoto 1|0] [--acesso-nao-assistido 1|0] [--gerenciamento-remoto 1|0] [--transferencia-arquivos 1|0].");
            }
        }

        return new DadosInstalador(servidor, token, terminal, naoAssistido, gerenciamento, transferencia);
    }

    /// <summary>
    /// Valor de TERMINAL_REMOTO: "1"/"sim"/"true" liga, "0"/"nao"/"false" desliga, vazio = não informado
    /// (o MSI sempre passa a opção; propriedade não definida chega vazia).
    /// </summary>
    /// <exception cref="ConfiguracaoInvalidaException">Valor desconhecido.</exception>
    public static bool? InterpretarTerminal(string valor) => InterpretarTrava(valor, "TERMINAL_REMOTO");

    /// <summary>Valor de ACESSO_NAO_ASSISTIDO, com as mesmas regras de TERMINAL_REMOTO.</summary>
    /// <exception cref="ConfiguracaoInvalidaException">Valor desconhecido.</exception>
    public static bool? InterpretarAcessoNaoAssistido(string valor) => InterpretarTrava(valor, "ACESSO_NAO_ASSISTIDO");

    /// <summary>Valor de GERENCIAMENTO_REMOTO, com as mesmas regras de TERMINAL_REMOTO.</summary>
    /// <exception cref="ConfiguracaoInvalidaException">Valor desconhecido.</exception>
    public static bool? InterpretarGerenciamentoRemoto(string valor) => InterpretarTrava(valor, "GERENCIAMENTO_REMOTO");

    /// <summary>Valor de TRANSFERENCIA_ARQUIVOS, com as mesmas regras de TERMINAL_REMOTO.</summary>
    /// <exception cref="ConfiguracaoInvalidaException">Valor desconhecido.</exception>
    public static bool? InterpretarTransferenciaArquivos(string valor) => InterpretarTrava(valor, "TRANSFERENCIA_ARQUIVOS");

    private static bool? InterpretarTrava(string valor, string propriedade) => valor.Trim().ToLowerInvariant() switch
    {
        "" => null,
        "1" or "sim" or "true" => true,
        "0" or "nao" or "não" or "false" => false,
        _ => throw new ConfiguracaoInvalidaException($"{propriedade} deve ser 1 (liberado) ou 0 (bloqueado).")
    };
}
