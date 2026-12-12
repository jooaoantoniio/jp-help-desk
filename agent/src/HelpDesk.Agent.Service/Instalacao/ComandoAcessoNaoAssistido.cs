using HelpDesk.Agent.Core.Configuracao;

namespace HelpDesk.Agent.Service.Instalacao;

/// <summary>
/// <c>JpHelpDesk.Agent.exe acesso-nao-assistido habilitar|desabilitar|status</c>: liga ou desliga a trava local do
/// acesso remoto sem aceite numa máquina já instalada (prompt como administrador). O serviço percebe a mudança no
/// próximo heartbeat e o painel web passa a mostrar o novo estado (ADR-018).
/// </summary>
public static class ComandoAcessoNaoAssistido
{
    public const string Comando = "acesso-nao-assistido";

    public static int Executar(IReadOnlyList<string> args, string caminhoConfiguracao, TextWriter saida)
    {
        var acao = args.Count > 1 ? args[1].ToLowerInvariant() : string.Empty;
        try
        {
            switch (acao)
            {
                case "habilitar":
                    ConfiguracaoInstalador.DefinirAcessoNaoAssistido(caminhoConfiguracao, true);
                    saida.WriteLine("Acesso não assistido LIBERADO: técnicos com a permissão 'Acesso não assistido' podem ver e controlar " +
                        "este computador sem a pergunta ao usuário. A barra com o nome do técnico aparece sempre.");
                    return 0;

                case "desabilitar":
                    ConfiguracaoInstalador.DefinirAcessoNaoAssistido(caminhoConfiguracao, false);
                    saida.WriteLine("Acesso não assistido BLOQUEADO: todo acesso remoto pergunta ao usuário antes.");
                    return 0;

                case "status":
                    var liberado = new Core.Armazenamento.ArquivoConfiguracao(caminhoConfiguracao).Ler().AcessoNaoAssistido;
                    saida.WriteLine(liberado ? "Acesso não assistido: liberado." : "Acesso não assistido: bloqueado.");
                    return 0;

                default:
                    saida.WriteLine("Uso: JpHelpDesk.Agent.exe acesso-nao-assistido habilitar|desabilitar|status");
                    return 2;
            }
        }
        catch (Exception e) when (e is ConfiguracaoInvalidaException or IOException or UnauthorizedAccessException)
        {
            saida.WriteLine("Não foi possível alterar o acesso não assistido: " + e.Message);
            return 1;
        }
    }
}
