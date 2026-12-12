using HelpDesk.Agent.Core.Armazenamento;

namespace HelpDesk.Agent.Core.Configuracao;

/// <summary>
/// Trava local das ações em processos e serviços (ADR-020): só "gerenciamentoRemoto": true no agent.json libera.
/// Lida a cada pedido (vale na hora em que um administrador local muda). Erro de leitura = travado.
/// </summary>
public class TravaGerenciamentoRemoto(IFonteConfiguracao configuracao)
{
    public virtual bool Liberado()
    {
        try
        {
            return configuracao.Ler().GerenciamentoRemoto;
        }
        catch (Exception e) when (e is ConfiguracaoInvalidaException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
