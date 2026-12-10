using System.Globalization;

namespace HelpDesk.Agent.Inventory;

/// <summary>Regras puras de limpeza dos dados brutos (testadas sem WMI nem registro).</summary>
internal static class Normalizacao
{
    /// <summary>
    /// Textos que fabricantes de placa-mãe e hipervisores deixam no firmware no lugar do valor real.
    /// Exibir "To be filled by O.E.M." como número de série só confunde o técnico: vira "não informado".
    /// </summary>
    private static readonly HashSet<string> Genericos = new(StringComparer.OrdinalIgnoreCase)
    {
        "To be filled by O.E.M.", "To Be Filled By O.E.M.", "Default string", "System manufacturer",
        "System Product Name", "System Serial Number", "System Version", "Not Applicable", "Not Specified",
        "None", "N/A", "NA", "0", "00000000", "0000000000", "123456789", "Base Board Serial Number",
        "Chassis Serial Number", "INVALID", "OEM", "O.E.M."
    };

    /// <summary>Remove espaços e caracteres de controle; vazio vira null; corta no tamanho máximo.</summary>
    public static string? Texto(object? valor, int maximo)
    {
        if (valor is null)
        {
            return null;
        }

        var texto = new string([.. (valor.ToString() ?? string.Empty).Where(c => !char.IsControl(c))]).Trim();
        // Nomes de CPU vêm com espaços repetidos ("Intel(R) Core(TM) i5-8250U  CPU @ 1.60GHz").
        while (texto.Contains("  ", StringComparison.Ordinal))
        {
            texto = texto.Replace("  ", " ", StringComparison.Ordinal);
        }

        if (texto.Length == 0)
        {
            return null;
        }

        return texto.Length > maximo ? texto[..maximo] : texto;
    }

    /// <summary>Como <see cref="Texto"/>, mas também descarta valores genéricos de firmware.</summary>
    public static string? TextoFirmware(object? valor, int maximo)
    {
        var texto = Texto(valor, maximo);
        return texto is null || Genericos.Contains(texto) ? null : texto;
    }

    /// <summary>Data de instalação do registro (REG_SZ "yyyyMMdd"); qualquer outro formato vira null.</summary>
    public static DateOnly? DataInstalacao(object? valor)
    {
        var texto = Texto(valor, 20);
        return texto is not null
               && DateOnly.TryParseExact(texto, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var data)
               && data.Year >= 1990
            ? data
            : null;
    }

    /// <summary>MSFT_PhysicalDisk.MediaType: 3 = HDD, 4 = SSD, 5 = SCM (memória persistente).</summary>
    public static string? TipoMidia(object? valor) => Convert.ToInt32(valor ?? 0, CultureInfo.InvariantCulture) switch
    {
        3 => "HDD",
        4 => "SSD",
        5 => "SCM",
        _ => null
    };

    /// <summary>MSFT_PhysicalDisk.BusType (enumeração STORAGE_BUS_TYPE).</summary>
    public static string? Barramento(object? valor) => Convert.ToInt32(valor ?? 0, CultureInfo.InvariantCulture) switch
    {
        1 => "SCSI",
        2 => "ATAPI",
        3 => "ATA",
        4 => "IEEE 1394",
        6 => "Fibre Channel",
        7 => "USB",
        8 => "RAID",
        9 => "iSCSI",
        10 => "SAS",
        11 => "SATA",
        12 => "SD",
        13 => "MMC",
        14 => "Virtual",
        15 => "Virtual (arquivo)",
        16 => "Espaços de Armazenamento",
        17 => "NVMe",
        18 => "SCM",
        19 => "UFS",
        _ => null
    };

    /// <summary>Endereço MAC no formato AA-BB-CC-DD-EE-FF; vazio ou só zeros vira null.</summary>
    public static string? Mac(byte[] bytes) =>
        bytes.Length == 0 || bytes.All(b => b == 0) ? null : string.Join('-', bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));

    /// <summary>Número positivo do WMI; ausente, zero ou negativo vira null.</summary>
    public static long? Positivo(object? valor)
    {
        if (valor is null)
        {
            return null;
        }

        try
        {
            var numero = Convert.ToInt64(valor, CultureInfo.InvariantCulture);
            return numero > 0 ? numero : null;
        }
        catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException)
        {
            return null;
        }
    }
}
