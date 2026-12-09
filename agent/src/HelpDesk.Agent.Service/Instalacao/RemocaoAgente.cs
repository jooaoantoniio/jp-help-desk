using HelpDesk.Agent.Core.Identidade;

namespace HelpDesk.Agent.Service.Instalacao;

/// <summary>
/// Limpeza da desinstalação (<c>JpHelpDesk.Agent.exe remover-dados</c>, chamado pelo MSI com o serviço já parado):
/// apaga a chave privada do CNG e a pasta de dados (configuração, estado e logs).
/// </summary>
/// <remarks>
/// Não é chamado numa atualização de versão: a identidade do computador continua a mesma.
/// No servidor, o dispositivo continua cadastrado até um administrador revogá-lo — sem a chave, ele não autentica mais.
/// </remarks>
public static class RemocaoAgente
{
    public const string Comando = "remover-dados";

    public static int Executar(IProvedorChave chave, string diretorioDados, TextWriter saida)
    {
        var falhas = 0;

        try
        {
            chave.Excluir();
            saida.WriteLine("Chave da identidade removida.");
        }
        catch (Exception e)
        {
            falhas++;
            saida.WriteLine($"Falha ao remover a chave da identidade: {e.Message}");
        }

        try
        {
            if (Directory.Exists(diretorioDados))
            {
                Directory.Delete(diretorioDados, recursive: true);
            }

            saida.WriteLine($"Pasta de dados removida: {diretorioDados}");
        }
        catch (Exception e)
        {
            falhas++;
            saida.WriteLine($"Falha ao remover a pasta de dados: {e.Message}");
        }

        return falhas == 0 ? 0 : 1;
    }
}
