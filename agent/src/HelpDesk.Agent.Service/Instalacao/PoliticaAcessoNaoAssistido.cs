using HelpDesk.Agent.Core.Armazenamento;
using HelpDesk.Agent.RemoteAccess;

namespace HelpDesk.Agent.Service.Instalacao;

/// <summary>O que a desinstalação desfaz da trava do acesso não assistido fora da pasta de dados (ADR-018, 4b).</summary>
public static class PoliticaAcessoNaoAssistido
{
    /// <summary>
    /// Com a trava liberada, a instalação ligou a política de Ctrl+Alt+Del por serviços: desliga. Com a trava bloqueada
    /// (ou sem configuração), não mexe — a política pode ser de outra pessoa. Falha aqui não impede a desinstalação.
    /// </summary>
    public static void AoDesinstalar(string caminhoConfiguracao, PoliticaCtrlAltDel politica, TextWriter saida)
    {
        try
        {
            if (File.Exists(caminhoConfiguracao) && new ArquivoConfiguracao(caminhoConfiguracao).Ler().AcessoNaoAssistido)
            {
                saida.WriteLine(politica.Aplicar(false));
            }
        }
        catch (Exception e)
        {
            saida.WriteLine("Falha ao desligar a política de Ctrl+Alt+Del: " + e.Message);
        }
    }
}
