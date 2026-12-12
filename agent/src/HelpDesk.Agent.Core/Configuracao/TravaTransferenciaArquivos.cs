using HelpDesk.Agent.Core.Armazenamento;

namespace HelpDesk.Agent.Core.Configuracao;

/// <summary>
/// Trava local da transferência de arquivos (ADR-020): só "transferenciaArquivos": true no agent.json libera.
/// Lida a cada pedido (vale na hora em que um administrador local muda). Erro de leitura = travado.
/// </summary>
public class TravaTransferenciaArquivos(IFonteConfiguracao configuracao)
{
    public virtual bool Liberado()
    {
        try
        {
            return configuracao.Ler().TransferenciaArquivos;
        }
        catch (Exception e) when (e is ConfiguracaoInvalidaException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
