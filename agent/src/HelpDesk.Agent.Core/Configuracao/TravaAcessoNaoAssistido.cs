using HelpDesk.Agent.Core.Armazenamento;

namespace HelpDesk.Agent.Core.Configuracao;

/// <summary>
/// Trava local do acesso não assistido (ADR-018): só "acessoNaoAssistido": true no agent.json libera. Lida a cada
/// pedido (vale na hora em que um administrador local muda). Erro de leitura = travado.
/// </summary>
public class TravaAcessoNaoAssistido(IFonteConfiguracao configuracao)
{
    public virtual bool Liberado()
    {
        try
        {
            return configuracao.Ler().AcessoNaoAssistido;
        }
        catch (Exception e) when (e is ConfiguracaoInvalidaException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
