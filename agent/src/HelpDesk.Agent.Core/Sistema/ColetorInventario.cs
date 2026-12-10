using System.Security.Cryptography;
using System.Text.Json;
using HelpDesk.Agent.Core.Contratos;

namespace HelpDesk.Agent.Core.Sistema;

/// <summary>Coleta o inventário do computador (implementação real: HelpDesk.Agent.Inventory).</summary>
public interface IColetorInventario
{
    /// <summary>
    /// Coleta tudo o que conseguir. Uma parte que falha (ex.: WMI corrompido) fica vazia e é registrada
    /// em log, sem impedir o resto do inventário.
    /// </summary>
    InventarioAgente Coletar();
}

public static class ResumoInventario
{
    private const long UmGiB = 1024L * 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Impressão digital do inventário para saber se algo mudou desde o último envio. Ignora o horário da
    /// coleta e arredonda o espaço livre para GiB: sem isso, o hash mudaria a cada coleta e o "só envia se
    /// mudou" não teria efeito.
    /// </summary>
    public static string Calcular(InventarioAgente inventario)
    {
        var comparavel = inventario with
        {
            ColetadoEm = default,
            Volumes = [.. inventario.Volumes.Select(v => v with { LivreBytes = v.LivreBytes / UmGiB })]
        };

        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(comparavel, Json)));
    }
}
