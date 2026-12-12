using System.Runtime.InteropServices;

namespace HelpDesk.Agent.SessionHelper.Captura;

/// <summary>
/// A "área de trabalho de entrada" é a que está na tela agora: <c>Default</c> (a do usuário) ou <c>Winlogon</c> (tela
/// de login, tela de bloqueio, Ctrl+Alt+Del e o pedido de UAC da área de trabalho segura). Captura DXGI, SendInput e
/// janelas só funcionam na área de trabalho da <b>thread</b> que os chama — por isso cada chamada de captura e de
/// entrada põe a thread atual na área de trabalho de entrada antes (ADR-018, 4b).
/// </summary>
/// <remarks>
/// Só um processo como SYSTEM consegue abrir a Winlogon. Fora disso (helper em desenvolvimento, como o próprio usuário),
/// <see cref="Seguir"/> não troca nada: a captura falha enquanto a área segura estiver na tela e volta sozinha depois.
/// Os handles ficam abertos até o processo sair (são poucos — uma por área de trabalho — e o Windows não deixa fechar
/// um que ainda esteja em uso por alguma thread).
/// </remarks>
public static partial class AreaTrabalhoEntrada
{
    private static readonly Lock Trava = new();
    private static readonly Dictionary<string, nint> Abertas = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Nome da área de trabalho na tela agora (<c>null</c>: sem permissão para abri-la).</summary>
    public static string? NomeAtual()
    {
        var entrada = OpenInputDesktop(0, false, AcessoTotal);
        if (entrada == 0)
        {
            return null;
        }

        try
        {
            return Nome(entrada);
        }
        finally
        {
            CloseDesktop(entrada);
        }
    }

    /// <summary>Nome da área de trabalho da thread atual.</summary>
    public static string? NomeDaThread() => Nome(GetThreadDesktop(GetCurrentThreadId()));

    /// <summary>
    /// Põe a thread atual na área de trabalho que está na tela.
    /// </summary>
    /// <returns><c>true</c> se a thread mudou de área de trabalho (quem guardava recursos da anterior deve recriá-los).</returns>
    public static bool Seguir()
    {
        var entrada = Abrir(out var nome);
        if (entrada == 0 || string.Equals(nome, NomeDaThread(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Falha se a thread tiver janelas (só a da barra tem, e ela não chama isto).
        return SetThreadDesktop(entrada);
    }

    /// <summary>Handle (guardado) da área de trabalho na tela agora; 0 se não puder abrir.</summary>
    public static nint Abrir(out string? nome)
    {
        nome = null;
        var entrada = OpenInputDesktop(0, false, AcessoTotal);
        if (entrada == 0)
        {
            return 0;
        }

        nome = Nome(entrada);
        if (nome is null)
        {
            CloseDesktop(entrada);
            return 0;
        }

        lock (Trava)
        {
            if (Abertas.TryGetValue(nome, out var guardada))
            {
                CloseDesktop(entrada);
                return guardada;
            }

            Abertas[nome] = entrada;
            return entrada;
        }
    }

    /// <summary>Põe a thread atual numa área de trabalho já aberta por <see cref="Abrir"/> (thread sem janelas).</summary>
    public static bool Usar(nint areaTrabalho) => SetThreadDesktop(areaTrabalho);

    private static string? Nome(nint areaTrabalho)
    {
        if (areaTrabalho == 0)
        {
            return null;
        }

        Span<char> buffer = stackalloc char[128];
        unsafe
        {
            fixed (char* p = buffer)
            {
                if (!GetUserObjectInformationW(areaTrabalho, UoiName, p, buffer.Length * sizeof(char), out var bytes))
                {
                    return null;
                }

                var tamanho = Math.Max(0, Math.Min(buffer.Length, bytes / sizeof(char)) - 1); // sem o '\0' final
                return new string(buffer[..tamanho]);
            }
        }
    }

    // ---------- Win32 ----------

    /// <summary>GENERIC_ALL: ler a tela, criar janelas e injetar entrada (DESKTOP_JOURNALPLAYBACK).</summary>
    private const uint AcessoTotal = 0x1000_0000;
    private const int UoiName = 2;

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint OpenInputDesktop(uint opcoes, [MarshalAs(UnmanagedType.Bool)] bool herdar, uint acesso);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseDesktop(nint areaTrabalho);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint GetThreadDesktop(uint thread);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetThreadDesktop(nint areaTrabalho);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetUserObjectInformationW(nint objeto, int indice, void* buffer, int tamanho, out int necessario);
}
