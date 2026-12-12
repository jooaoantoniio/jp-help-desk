using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace HelpDesk.Agent.RemoteAccess;

/// <summary>Processo do helper aberto pelo serviço.</summary>
public interface IProcessoHelper : IDisposable
{
    int Pid { get; }

    /// <summary>Código de saída quando o processo terminar.</summary>
    Task<int> AguardarSaidaAsync(CancellationToken ct);

    /// <summary>Encerra à força (o helper não saiu sozinho depois de "Parar").</summary>
    void Encerrar();
}

public interface ILancadorHelper
{
    /// <summary>Abre <c>JpHelpDesk.Agent.exe sessao-helper &lt;pipe&gt;</c> na sessão do Windows indicada.</summary>
    IProcessoHelper Iniciar(int sessaoId, string pipe);

    /// <summary>
    /// O helper aberto alcança a área de trabalho segura (tela de login, bloqueio, UAC) e janelas de administrador:
    /// só quando o serviço roda como SYSTEM.
    /// </summary>
    bool AlcancaTelaSegura => false;

    /// <summary>O helper pode ser aberto nessa sessão do Windows (outra que não a deste processo: só como SYSTEM).</summary>
    bool AlcancaSessao(int sessaoId) => true;
}

/// <summary>
/// Abre o helper (o mesmo executável do serviço, ADR-015) na sessão do usuário.
/// <list type="bullet">
/// <item><b>Como serviço (SYSTEM):</b> duplica o token do próprio serviço, troca a sessão do token para a do usuário
/// (<c>SetTokenInformation(TokenSessionId)</c>, que exige o privilégio TCB que só o SYSTEM tem) e cria o processo na
/// área de trabalho <c>winsta0\default</c> dessa sessão. O helper roda como SYSTEM — necessário para ver e controlar
/// a tela de login, o UAC e janelas de administrador (ADR-018, 4b) — mas só fala com o serviço, pelo pipe, e mostra a
/// barra em toda área de trabalho que aparecer.</item>
/// <item><b>Fora do serviço (desenvolvimento):</b> processo comum na sessão atual, mesmo usuário (o pipe só aceita o
/// mesmo usuário).</item>
/// </list>
/// </summary>
public sealed partial class LancadorHelperWindows(string executavel) : ILancadorHelper
{
    public const string Comando = "sessao-helper";

    public bool AlcancaSessao(int sessaoId) => AlcancaTelaSegura || sessaoId == Process.GetCurrentProcess().SessionId;

    public bool AlcancaTelaSegura
    {
        get
        {
            using var identidade = WindowsIdentity.GetCurrent();
            return identidade.IsSystem;
        }
    }

    public IProcessoHelper Iniciar(int sessaoId, string pipe)
    {
        using var identidade = WindowsIdentity.GetCurrent();
        return identidade.IsSystem ? IniciarComoSistema(sessaoId, pipe) : IniciarNaSessaoAtual(pipe);
    }

    private IProcessoHelper IniciarNaSessaoAtual(string pipe)
    {
        var processo = Process.Start(new ProcessStartInfo(executavel, [Comando, pipe])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        }) ?? throw new InvalidOperationException("O helper não foi iniciado.");
        return new ProcessoHelper(processo, null);
    }

    private IProcessoHelper IniciarComoSistema(int sessaoId, string pipe)
    {
        if (!OpenProcessToken(GetCurrentProcess(), TokenDuplicate | TokenQuery | TokenAssignPrimary | TokenAdjustDefault | TokenAdjustSessionId, out var proprio))
        {
            throw Falha("OpenProcessToken");
        }

        using (proprio)
        {
            if (!DuplicateTokenEx(proprio, MaximumAllowed, 0, SecurityImpersonation, TokenPrimary, out var token))
            {
                throw Falha("DuplicateTokenEx");
            }

            using (token)
            {
                if (!SetTokenInformation(token, TokenSessionIdClasse, in sessaoId, sizeof(int)))
                {
                    throw Falha("SetTokenInformation(TokenSessionId)");
                }

                var inicio = new StartupInfo { Tamanho = Marshal.SizeOf<StartupInfo>() };
                var area = Marshal.StringToHGlobalUni(@"winsta0\default");
                // A API pode escrever na linha de comando: buffer próprio, nunca uma string .NET fixada.
                var linha = Marshal.StringToHGlobalUni($"\"{executavel}\" {Comando} {pipe}");
                try
                {
                    inicio.AreaDeTrabalho = area;
                    if (!CreateProcessAsUserW(token, executavel, linha, 0, 0, false, CreateNoWindow | CreateUnicodeEnvironment,
                            0, Path.GetDirectoryName(executavel), in inicio, out var info))
                    {
                        throw Falha("CreateProcessAsUser");
                    }

                    CloseHandle(info.Thread);
                    var handle = new SafeProcessHandle(info.Processo, ownsHandle: true);
                    return new ProcessoHelper(Process.GetProcessById(info.ProcessoId), handle);
                }
                finally
                {
                    Marshal.FreeHGlobal(area);
                    Marshal.FreeHGlobal(linha);
                }
            }
        }
    }

    private static Win32Exception Falha(string funcao)
    {
        var erro = Marshal.GetLastPInvokeError();
        return new Win32Exception(erro, $"Não foi possível abrir o helper na sessão do usuário ({funcao}: {new Win32Exception(erro).Message}).");
    }

    /// <param name="handle">Handle original do CreateProcess: mantido aberto até o fim, para o PID não ser reaproveitado.</param>
    private sealed class ProcessoHelper(Process processo, SafeProcessHandle? handle) : IProcessoHelper
    {
        public int Pid { get; } = processo.Id;

        public async Task<int> AguardarSaidaAsync(CancellationToken ct)
        {
            await processo.WaitForExitAsync(ct);
            return processo.ExitCode;
        }

        public void Encerrar()
        {
            try
            {
                processo.Kill();
            }
            catch (InvalidOperationException)
            {
                // Já terminou.
            }
        }

        public void Dispose()
        {
            processo.Dispose();
            handle?.Dispose();
        }
    }

    // ---------- Win32 ----------

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Tamanho;
        public nint Reservado;
        public nint AreaDeTrabalho;
        public nint Titulo;
        public int X, Y, Largura, Altura, Colunas, Linhas, Atributos, Opcoes;
        public short MostrarJanela, Reservado2;
        public nint Reservado3, Entrada, Saida, Erro;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Processo;
        public nint Thread;
        public int ProcessoId;
        public int ThreadId;
    }

    private const uint TokenAssignPrimary = 0x1, TokenDuplicate = 0x2, TokenQuery = 0x8, TokenAdjustDefault = 0x80,
        TokenAdjustSessionId = 0x100, MaximumAllowed = 0x0200_0000;
    private const int SecurityImpersonation = 2, TokenPrimary = 1, TokenSessionIdClasse = 12;
    private const uint CreateNoWindow = 0x0800_0000, CreateUnicodeEnvironment = 0x400;

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(nint processo, uint acesso, out SafeAccessTokenHandle token);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DuplicateTokenEx(SafeAccessTokenHandle token, uint acesso, nint atributos, int nivel, int tipo, out SafeAccessTokenHandle novo);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetTokenInformation(SafeAccessTokenHandle token, int classe, in int valor, int tamanho);

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateProcessAsUserW(SafeAccessTokenHandle token, string aplicativo, nint linhaComando,
        nint atributosProcesso, nint atributosThread, [MarshalAs(UnmanagedType.Bool)] bool herdarHandles, uint opcoes,
        nint ambiente, string? diretorio, in StartupInfo inicio, out ProcessInformation info);
}
