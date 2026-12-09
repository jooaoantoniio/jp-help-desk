using System.Security.Cryptography;
using Microsoft.Extensions.Caching.Memory;

namespace JpHelpDesk.Api.Services.Agentes;

/// <summary>
/// Desafios (nonces) de autenticação dos agentes: aleatórios, válidos por pouco tempo e de uso único.
/// Uso único impede que uma resposta capturada seja reenviada (replay).
/// </summary>
/// <remarks>
/// Ficam em memória: com mais de uma instância da API seria preciso um cache distribuído
/// (decisão registrada em docs/remote-management/decisoes.md).
/// </remarks>
public class DesafiosAgente(IMemoryCache cache)
{
    public static readonly TimeSpan Validade = TimeSpan.FromSeconds(60);

    // "Ler e apagar" precisa ser atômico: sem a trava, duas requisições simultâneas com o mesmo
    // desafio poderiam ambas encontrá-lo antes de qualquer uma removê-lo.
    private readonly Lock _trava = new();

    public string Criar(Guid dispositivoId)
    {
        var desafio = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        cache.Set(Chave(dispositivoId, desafio), true, Validade);
        return desafio;
    }

    /// <summary>Devolve true uma única vez para cada desafio emitido e ainda válido.</summary>
    public bool Consumir(Guid dispositivoId, string desafio)
    {
        var chave = Chave(dispositivoId, desafio);
        lock (_trava)
        {
            if (!cache.TryGetValue(chave, out _))
            {
                return false;
            }

            cache.Remove(chave);
            return true;
        }
    }

    private static string Chave(Guid dispositivoId, string desafio) => $"desafio-agente:{dispositivoId:N}:{desafio}";
}
