using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Sistema;

namespace HelpDesk.Agent.Inventory;

/// <summary>
/// Monitoramento contínuo pelas APIs do Windows, sem WMI (que leva centenas de milissegundos por consulta):
/// GetSystemTimes para a CPU, GlobalMemoryStatusEx para a memória e DriveInfo para os volumes fixos.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed partial class MedidorRecursosWindows : IMedidorRecursos
{
    public TemposCpu LerTemposCpu()
    {
        if (!GetSystemTimes(out var ocioso, out var kernel, out var usuario))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        return new TemposCpu(ocioso, kernel, usuario);
    }

    public MemoriaSistema LerMemoria()
    {
        var status = new StatusMemoria { Tamanho = (uint)Marshal.SizeOf<StatusMemoria>() };
        if (!GlobalMemoryStatusEx(ref status))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        return new MemoriaSistema((long)status.TotalFisica, (long)status.DisponivelFisica);
    }

    public IReadOnlyList<VolumeMetricaAgente> LerVolumes()
    {
        var volumes = new List<VolumeMetricaAgente>();
        foreach (var unidade in DriveInfo.GetDrives())
        {
            try
            {
                if (unidade.DriveType != DriveType.Fixed || !unidade.IsReady || unidade.TotalSize <= 0)
                {
                    continue;
                }

                // TotalFreeSpace (e não AvailableFreeSpace): o quanto o disco está cheio de verdade, sem cotas.
                volumes.Add(new VolumeMetricaAgente(unidade.Name.TrimEnd('\\'), unidade.TotalSize, unidade.TotalFreeSpace));
            }
            catch (IOException)
            {
                // Volume que sumiu entre a lista e a leitura: fica para a próxima amostra.
            }
            catch (UnauthorizedAccessException)
            {
            }

            if (volumes.Count == LimitesMetricas.MaximoVolumes)
            {
                break;
            }
        }

        return volumes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StatusMemoria
    {
        public uint Tamanho;
        public uint CargaMemoria;
        public ulong TotalFisica;
        public ulong DisponivelFisica;
        public ulong TotalPaginacao;
        public ulong DisponivelPaginacao;
        public ulong TotalVirtual;
        public ulong DisponivelVirtual;
        public ulong DisponivelVirtualEstendida;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out long ocioso, out long kernel, out long usuario);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref StatusMemoria status);
}
