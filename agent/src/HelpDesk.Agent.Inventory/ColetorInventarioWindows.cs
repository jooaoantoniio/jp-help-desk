using System.Diagnostics;
using System.Runtime.Versioning;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Sistema;
using Microsoft.Extensions.Logging;

namespace HelpDesk.Agent.Inventory;

/// <summary>
/// Junta as partes do inventário. Cada parte é independente: se uma falhar (WMI corrompido, permissão,
/// tempo esgotado), ela vai vazia, o motivo vai para o log e o resto do inventário segue.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ColetorInventarioWindows(TimeProvider tempo, ILogger<ColetorInventarioWindows> logger) : IColetorInventario
{
    private static readonly HardwareInventario HardwareVazio = new(null, null, null, null, null, null, null);

    public InventarioAgente Coletar()
    {
        var cronometro = Stopwatch.StartNew();

        var inventario = new InventarioAgente(
            tempo.GetUtcNow(),
            Parte("hardware", Wmi.Hardware, HardwareVazio),
            Parte("usuários", Sessoes.Ler, []),
            Parte("discos", Wmi.Discos, []),
            Parte("volumes", Volumes.Ler, []),
            Parte("rede", Redes.Ler, []),
            Parte("programas instalados", Softwares.Ler, []));

        logger.LogInformation(
            "Inventário coletado em {Milissegundos} ms: {Discos} disco(s), {Volumes} volume(s), {Redes} placa(s) de rede, {Usuarios} sessão(ões), {Programas} programa(s).",
            cronometro.ElapsedMilliseconds, inventario.Discos.Count, inventario.Volumes.Count, inventario.Redes.Count,
            inventario.Usuarios.Count, inventario.Softwares.Count);

        return inventario;
    }

    private T Parte<T>(string nome, Func<T> coletar, T vazio)
    {
        try
        {
            return coletar();
        }
        catch (Exception e)
        {
            logger.LogWarning("Inventário: não foi possível coletar {Parte} ({Erro}: {Mensagem}).", nome, e.GetType().Name, e.Message);
            return vazio;
        }
    }
}

/// <summary>Volumes com letra (C:, D:) e espaço livre, pelo próprio .NET (sem WMI).</summary>
internal static class Volumes
{
    public static List<VolumeInventario> Ler() =>
    [
        .. DriveInfo.GetDrives()
            .Where(d => d.DriveType is DriveType.Fixed or DriveType.Removable && d.IsReady)
            .Select(d => new VolumeInventario(
                d.Name.TrimEnd('\\'),
                Normalizacao.Texto(d.VolumeLabel, LimitesInventario.TamanhoTextoCurto),
                Normalizacao.Texto(d.DriveFormat, LimitesInventario.TamanhoTextoCurto),
                d.TotalSize,
                d.TotalFreeSpace)) // não AvailableFreeSpace: esse desconta a cota do usuário (aqui, SYSTEM)
            .Take(LimitesInventario.MaximoVolumes)
    ];
}
