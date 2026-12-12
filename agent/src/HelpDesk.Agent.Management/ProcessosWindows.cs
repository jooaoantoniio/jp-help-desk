using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Sistema;

namespace HelpDesk.Agent.Management;

/// <summary>
/// Processos do Windows (ADR-020). A lista vem de <c>WTSEnumerateProcessesEx</c>, que devolve, numa chamada só e sem
/// abrir cada processo, nome, sessão, conta e tempos de CPU, inclusive dos processos protegidos. A CPU é a diferença
/// de duas leituras com ~1 s de intervalo.
/// </summary>
internal sealed partial class ProcessosWindows
{
    /// <summary>Intervalo entre as duas leituras de tempo de CPU.</summary>
    internal static TimeSpan IntervaloCpu { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Processos que o agente nunca encerra, mesmo com a trava liberada: o Windows trava ou reinicia sem eles. Os
    /// marcados como críticos pelo próprio Windows (<c>IsProcessCritical</c>) também são recusados.
    /// </summary>
    private static readonly HashSet<string> Protegidos = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "System Idle Process", "Registry", "Memory Compression", "Secure System",
        "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe", "services.exe", "lsass.exe", "lsaiso.exe"
    };

    /// <summary>Executável do agente: encerrar o serviço ou o helper da sessão pelo painel não é permitido.</summary>
    private readonly string _executavelAgente;
    private readonly int _pidAgente = Environment.ProcessId;
    private readonly Dictionary<string, string> _contas = [];

    public ProcessosWindows(string? executavelAgente = null)
    {
        _executavelAgente = Path.GetFileName(executavelAgente ?? Environment.ProcessPath ?? "JpHelpDesk.Agent.exe");
    }

    public IReadOnlyList<ProcessoAgente> Listar(CancellationToken ct)
    {
        var antes = LerWts();
        var relogio = Stopwatch.StartNew();
        ct.WaitHandle.WaitOne(IntervaloCpu);
        ct.ThrowIfCancellationRequested();
        var depois = LerWts();
        var decorrido = relogio.Elapsed.Ticks * (double)Environment.ProcessorCount;

        // Memória: o WTS informa em 32 bits (estoura acima de 4 GB); a lista do .NET tem 64 bits sem abrir os processos.
        var memoria = new Dictionary<int, long>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                memoria[p.Id] = p.WorkingSet64;
            }
        }

        var lista = new List<ProcessoAgente>(depois.Count);
        // PID 0 é o processo ocioso do sistema: o "uso de CPU" dele é o tempo livre, e apareceria no topo da lista.
        var reais = depois.Values.Where(d => d.Pid != 0);
        foreach (var d in reais.OrderBy(d => d.Nome, StringComparer.OrdinalIgnoreCase).Take(LimitesGerenciamento.MaximoProcessos))
        {
            var cpu = antes.TryGetValue(d.Pid, out var a) && decorrido > 0
                ? Math.Clamp((d.TempoCpu - a.TempoCpu) / decorrido * 100, 0, 100)
                : 0;
            lista.Add(new ProcessoAgente(
                d.Pid,
                Limitar(d.Nome),
                d.SessaoId,
                Conta(d.Sid),
                memoria.GetValueOrDefault(d.Pid, d.MemoriaWts),
                Math.Round(cpu, 1),
                Inicio(d.Pid)));
        }

        return lista;
    }

    public ResultadoGerenciamento Encerrar(int pid, string nome, DateTimeOffset? iniciadoEm)
    {
        if (pid <= 4 || Protegidos.Contains(nome))
        {
            return new(false, $"\"{nome}\" é um processo essencial do Windows e não pode ser encerrado pelo painel.");
        }

        if (pid == _pidAgente || string.Equals(nome, _executavelAgente, StringComparison.OrdinalIgnoreCase))
        {
            return new(false, "O agente do HelpDesk não pode ser encerrado pelo painel. Para encerrar um acesso remoto, use o botão da sessão.");
        }

        Process processo;
        try
        {
            processo = Process.GetProcessById(pid);
        }
        catch (ArgumentException)
        {
            return new(false, $"O processo {pid} já não existe.");
        }

        using (processo)
        {
            // O PID pode ter sido reusado desde a lista: só encerra se continua sendo o mesmo programa.
            if (!string.Equals(processo.ProcessName, Path.GetFileNameWithoutExtension(nome), StringComparison.OrdinalIgnoreCase))
            {
                return new(false, $"O processo {pid} agora é outro programa (\"{processo.ProcessName}\"). Atualize a lista.");
            }

            if (iniciadoEm is { } esperado && Inicio(processo) is { } inicio && (inicio - esperado).Duration() > TimeSpan.FromSeconds(1))
            {
                return new(false, $"O processo {pid} foi reiniciado desde a lista (outro \"{nome}\"). Atualize a lista.");
            }

            if (Critico(processo))
            {
                return new(false, $"\"{nome}\" está marcado como crítico pelo Windows e não pode ser encerrado pelo painel.");
            }

            try
            {
                processo.Kill();
            }
            catch (Win32Exception e)
            {
                return new(false, $"O Windows recusou encerrar \"{nome}\" ({pid}): {e.Message}");
            }
            catch (InvalidOperationException)
            {
                return new(true, $"\"{nome}\" ({pid}) já tinha terminado.");
            }

            return processo.WaitForExit(TimeSpan.FromSeconds(10))
                ? new(true, $"\"{nome}\" ({pid}) encerrado.")
                : new(false, $"\"{nome}\" ({pid}) recebeu o pedido de encerramento mas ainda não terminou após 10 s.");
        }
    }

    private static DateTimeOffset? Inicio(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return Inicio(p);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static DateTimeOffset? Inicio(Process p)
    {
        try
        {
            return new DateTimeOffset(p.StartTime.ToUniversalTime(), TimeSpan.Zero);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            return null; // processo protegido ou que acabou de sair
        }
    }

    private static bool Critico(Process p)
    {
        try
        {
            return IsProcessCritical(p.SafeHandle, out var critico) && critico;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return true; // sem conseguir conferir, não arrisca
        }
    }

    private string? Conta(string? sid)
    {
        if (sid is null)
        {
            return null;
        }

        if (_contas.TryGetValue(sid, out var conta))
        {
            return conta;
        }

        try
        {
            conta = new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value;
        }
        catch (Exception e) when (e is IdentityNotMappedException or SystemException)
        {
            conta = sid;
        }

        return _contas[sid] = Limitar(conta);
    }

    private static string Limitar(string texto) =>
        texto.Length > LimitesGerenciamento.MaximoCaracteresNome ? texto[..LimitesGerenciamento.MaximoCaracteresNome] : texto;

    private sealed record LeituraWts(int Pid, string Nome, int SessaoId, string? Sid, long MemoriaWts, long TempoCpu);

    private static Dictionary<int, LeituraWts> LerWts()
    {
        var nivel = 1;
        if (!WTSEnumerateProcessesExW(IntPtr.Zero, ref nivel, QualquerSessao, out var ponteiro, out var quantidade))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "Não foi possível listar os processos.");
        }

        try
        {
            var lista = new Dictionary<int, LeituraWts>((int)quantidade);
            var tamanho = Marshal.SizeOf<WtsProcessInfoEx>();
            for (var i = 0; i < quantidade; i++)
            {
                var info = Marshal.PtrToStructure<WtsProcessInfoEx>(ponteiro + i * tamanho);
                var nome = Marshal.PtrToStringUni(info.NomeProcesso) ?? "?";
                string? sid = null;
                if (info.SidUsuario != IntPtr.Zero)
                {
                    try
                    {
                        sid = new SecurityIdentifier(info.SidUsuario).Value;
                    }
                    catch (ArgumentException)
                    {
                    }
                }

                lista[(int)info.ProcessoId] = new LeituraWts(
                    (int)info.ProcessoId, nome, (int)info.SessaoId, sid, info.WorkingSet, info.TempoUsuario + info.TempoKernel);
            }

            return lista;
        }
        finally
        {
            WTSFreeMemoryExW(TipoProcessInfoNivel1, ponteiro, quantidade);
        }
    }

    // ---------- Interop ----------

    private const int QualquerSessao = unchecked((int)0xFFFFFFFE);
    private const int TipoProcessInfoNivel1 = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct WtsProcessInfoEx
    {
        public uint SessaoId;
        public uint ProcessoId;
        public IntPtr NomeProcesso;
        public IntPtr SidUsuario;
        public uint Threads;
        public uint Handles;
        public uint UsoPaginacao;
        public uint PicoPaginacao;
        public uint WorkingSet;
        public uint PicoWorkingSet;
        public long TempoUsuario;
        public long TempoKernel;
    }

    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSEnumerateProcessesExW(IntPtr servidor, ref int nivel, int sessao, out IntPtr processos, out uint quantidade);

    [LibraryImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSFreeMemoryExW(int tipo, IntPtr memoria, uint quantidade);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsProcessCritical(Microsoft.Win32.SafeHandles.SafeProcessHandle processo, [MarshalAs(UnmanagedType.Bool)] out bool critico);
}
