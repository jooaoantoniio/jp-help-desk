using System.Management;
using System.Runtime.Versioning;
using HelpDesk.Agent.Core.Contratos;

namespace HelpDesk.Agent.Inventory;

/// <summary>
/// Consultas WMI (o "JMX do Windows"). Os valores são copiados para dicionários e os objetos COM são
/// liberados na hora, para não deixar referências abertas no serviço.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class Wmi
{
    private const string Cimv2 = @"root\cimv2";
    private const string Armazenamento = @"root\Microsoft\Windows\Storage";

    private static readonly TimeSpan Limite = TimeSpan.FromSeconds(30);

    public static List<Dictionary<string, object?>> Consultar(string escopo, string classe, params string[] propriedades)
    {
        var opcoes = new System.Management.EnumerationOptions { Timeout = Limite, ReturnImmediately = true, Rewindable = false };
        using var pesquisa = new ManagementObjectSearcher(
            new ManagementScope(escopo), new SelectQuery(classe, null, propriedades), opcoes);
        using var resultados = pesquisa.Get();

        var linhas = new List<Dictionary<string, object?>>();
        foreach (var objeto in resultados)
        {
            using (objeto)
            {
                linhas.Add(propriedades.ToDictionary(p => p, p => (object?)objeto[p]));
            }
        }

        return linhas;
    }

    public static HardwareInventario Hardware()
    {
        var sistema = Consultar(Cimv2, "Win32_ComputerSystem", "Manufacturer", "Model", "TotalPhysicalMemory").FirstOrDefault() ?? [];
        var bios = Consultar(Cimv2, "Win32_BIOS", "SerialNumber").FirstOrDefault() ?? [];
        var processadores = Consultar(Cimv2, "Win32_Processor", "Name", "NumberOfCores", "NumberOfLogicalProcessors");

        // Memória instalada (soma dos pentes). Se o firmware não informar os pentes (algumas VMs),
        // fica a memória utilizável que o Windows enxerga.
        var memoria = Consultar(Cimv2, "Win32_PhysicalMemory", "Capacity").Sum(m => Normalizacao.Positivo(m["Capacity"]) ?? 0);
        if (memoria == 0)
        {
            memoria = Normalizacao.Positivo(sistema.GetValueOrDefault("TotalPhysicalMemory")) ?? 0;
        }

        return new HardwareInventario(
            Normalizacao.TextoFirmware(sistema.GetValueOrDefault("Manufacturer"), LimitesInventario.TamanhoTexto),
            Normalizacao.TextoFirmware(sistema.GetValueOrDefault("Model"), LimitesInventario.TamanhoTexto),
            Normalizacao.TextoFirmware(bios.GetValueOrDefault("SerialNumber"), LimitesInventario.TamanhoTextoCurto),
            Normalizacao.Texto(processadores.FirstOrDefault()?.GetValueOrDefault("Name"), LimitesInventario.TamanhoTexto),
            Somar(processadores, "NumberOfCores"),
            Somar(processadores, "NumberOfLogicalProcessors"),
            memoria > 0 ? memoria : null);
    }

    /// <summary>
    /// Discos físicos. MSFT_PhysicalDisk (Windows 8 / Server 2012+) diz se é SSD ou HDD;
    /// se o namespace de armazenamento não responder, cai para Win32_DiskDrive (sem tipo de mídia).
    /// </summary>
    public static List<DiscoInventario> Discos()
    {
        try
        {
            return
            [
                .. Consultar(Armazenamento, "MSFT_PhysicalDisk", "FriendlyName", "Size", "MediaType", "BusType")
                    .Select(d => new DiscoInventario(
                        Normalizacao.Texto(d["FriendlyName"], LimitesInventario.TamanhoTexto) ?? "(sem nome)",
                        Normalizacao.Positivo(d["Size"]) ?? 0,
                        Normalizacao.TipoMidia(d["MediaType"]),
                        Normalizacao.Barramento(d["BusType"])))
                    .Take(LimitesInventario.MaximoDiscos)
            ];
        }
        catch (ManagementException)
        {
            return
            [
                .. Consultar(Cimv2, "Win32_DiskDrive", "Model", "Size", "InterfaceType")
                    .Select(d => new DiscoInventario(
                        Normalizacao.Texto(d["Model"], LimitesInventario.TamanhoTexto) ?? "(sem nome)",
                        Normalizacao.Positivo(d["Size"]) ?? 0,
                        null,
                        Normalizacao.Texto(d["InterfaceType"], LimitesInventario.TamanhoTextoCurto)))
                    .Take(LimitesInventario.MaximoDiscos)
            ];
        }
    }

    private static int? Somar(List<Dictionary<string, object?>> linhas, string propriedade)
    {
        var total = linhas.Sum(l => Normalizacao.Positivo(l.GetValueOrDefault(propriedade)) ?? 0);
        return total > 0 ? (int)Math.Min(total, int.MaxValue) : null;
    }
}
