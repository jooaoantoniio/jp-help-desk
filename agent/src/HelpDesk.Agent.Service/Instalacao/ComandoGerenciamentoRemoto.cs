using HelpDesk.Agent.Core.Configuracao;

namespace HelpDesk.Agent.Service.Instalacao;

/// <summary>
/// <c>JpHelpDesk.Agent.exe gerenciamento-remoto habilitar|desabilitar|status</c>: liga ou desliga a trava local das
/// ações em processos e serviços numa máquina já instalada (prompt como administrador). O serviço percebe a mudança
/// no próximo heartbeat e o painel web passa a mostrar o novo estado (ADR-020).
/// </summary>
public static class ComandoGerenciamentoRemoto
{
    public const string Comando = "gerenciamento-remoto";

    public static int Executar(IReadOnlyList<string> args, string caminhoConfiguracao, TextWriter saida)
    {
        var acao = args.Count > 1 ? args[1].ToLowerInvariant() : string.Empty;
        try
        {
            switch (acao)
            {
                case "habilitar":
                    ConfiguracaoInstalador.DefinirGerenciamentoRemoto(caminhoConfiguracao, true);
                    saida.WriteLine("Gerenciamento remoto LIBERADO: técnicos com a permissão 'Gerenciamento remoto' podem encerrar " +
                        "processos e iniciar, parar ou reiniciar serviços neste computador.");
                    return 0;

                case "desabilitar":
                    ConfiguracaoInstalador.DefinirGerenciamentoRemoto(caminhoConfiguracao, false);
                    saida.WriteLine("Gerenciamento remoto BLOQUEADO: o painel só vê as listas de processos e serviços.");
                    return 0;

                case "status":
                    var liberado = new Core.Armazenamento.ArquivoConfiguracao(caminhoConfiguracao).Ler().GerenciamentoRemoto;
                    saida.WriteLine(liberado ? "Gerenciamento remoto: liberado." : "Gerenciamento remoto: bloqueado.");
                    return 0;

                default:
                    saida.WriteLine("Uso: JpHelpDesk.Agent.exe gerenciamento-remoto habilitar|desabilitar|status");
                    return 2;
            }
        }
        catch (Exception e) when (e is ConfiguracaoInvalidaException or IOException or UnauthorizedAccessException)
        {
            saida.WriteLine("Não foi possível alterar o gerenciamento remoto: " + e.Message);
            return 1;
        }
    }
}
