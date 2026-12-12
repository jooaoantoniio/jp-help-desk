using HelpDesk.Agent.Core.Configuracao;

namespace HelpDesk.Agent.Service.Instalacao;

/// <summary>
/// <c>JpHelpDesk.Agent.exe transferencia-arquivos habilitar|desabilitar|status</c>: liga ou desliga a trava local da
/// transferência de arquivos numa máquina já instalada (prompt como administrador). O serviço percebe a mudança no
/// próximo heartbeat e o painel web passa a mostrar o novo estado (ADR-020).
/// </summary>
public static class ComandoTransferenciaArquivos
{
    public const string Comando = "transferencia-arquivos";

    public static int Executar(IReadOnlyList<string> args, string caminhoConfiguracao, TextWriter saida)
    {
        var acao = args.Count > 1 ? args[1].ToLowerInvariant() : string.Empty;
        try
        {
            switch (acao)
            {
                case "habilitar":
                    ConfiguracaoInstalador.DefinirTransferenciaArquivos(caminhoConfiguracao, true);
                    saida.WriteLine("Transferência de arquivos LIBERADA: técnicos com a permissão 'Transferência de arquivos' podem " +
                        "ver pastas, baixar e enviar arquivos (até 100 MB) neste computador.");
                    return 0;

                case "desabilitar":
                    ConfiguracaoInstalador.DefinirTransferenciaArquivos(caminhoConfiguracao, false);
                    saida.WriteLine("Transferência de arquivos BLOQUEADA: o painel não vê nem copia arquivos deste computador.");
                    return 0;

                case "status":
                    var liberado = new Core.Armazenamento.ArquivoConfiguracao(caminhoConfiguracao).Ler().TransferenciaArquivos;
                    saida.WriteLine(liberado ? "Transferência de arquivos: liberada." : "Transferência de arquivos: bloqueada.");
                    return 0;

                default:
                    saida.WriteLine("Uso: JpHelpDesk.Agent.exe transferencia-arquivos habilitar|desabilitar|status");
                    return 2;
            }
        }
        catch (Exception e) when (e is ConfiguracaoInvalidaException or IOException or UnauthorizedAccessException)
        {
            saida.WriteLine("Não foi possível alterar a transferência de arquivos: " + e.Message);
            return 1;
        }
    }
}
