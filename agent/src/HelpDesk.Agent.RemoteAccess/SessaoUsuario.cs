using System.Runtime.InteropServices;

namespace HelpDesk.Agent.RemoteAccess;

/// <summary>Sessão do Windows com um usuário na tela.</summary>
/// <param name="Usuario">DOMINIO\nome (ou só nome).</param>
public sealed record SessaoUsuario(int SessaoId, string Usuario);

/// <summary>Resposta do usuário ao pedido de acesso.</summary>
public enum RespostaAceite
{
    Permitido,
    Negado,
    SemResposta,
}

/// <summary>O que o acesso remoto pergunta ao Windows (abstração para testes).</summary>
public interface IAmbienteSessao
{
    /// <summary>Sessão que está na tela física (console), se houver alguém conectado nela.</summary>
    SessaoUsuario? SessaoAtiva();

    /// <summary>
    /// Sessão na tela física mesmo sem ninguém conectado (tela de login); <c>null</c> se não houver. Só o acesso não
    /// assistido usa, e só como SYSTEM (ADR-018, 4b).
    /// </summary>
    int? SessaoConsole() => SessaoAtiva()?.SessaoId;

    /// <summary>Mostra "Permitir/Negar" na sessão e espera a resposta (no máximo <paramref name="limite"/>).</summary>
    Task<RespostaAceite> PerguntarAsync(int sessaoId, string titulo, string mensagem, TimeSpan limite, CancellationToken ct);
}

/// <summary>
/// Windows: sessão do console por <c>WTSGetActiveConsoleSessionId</c> e pergunta por <c>WTSSendMessage</c> — a
/// caixa de mensagem é desenhada pelo próprio Windows na sessão do usuário (o serviço não precisa de janela própria),
/// com tempo limite: sem resposta, vale como "Negar".
/// </summary>
/// <remarks>
/// O botão padrão é "Não" (Enter ou Esc não permitem por engano). Sessões remotas (RDP) e várias sessões ficam para a
/// parte 4c da Fase 4.
/// </remarks>
public sealed partial class AmbienteSessaoWindows : IAmbienteSessao
{
    public SessaoUsuario? SessaoAtiva()
    {
        var sessao = WTSGetActiveConsoleSessionId();
        if (sessao == SemSessao)
        {
            return null;
        }

        var nome = Consultar(sessao, WtsUserName);
        if (string.IsNullOrEmpty(nome))
        {
            return null; // tela de login, ninguém conectado
        }

        var dominio = Consultar(sessao, WtsDomainName);
        return new SessaoUsuario((int)sessao, string.IsNullOrEmpty(dominio) ? nome : $@"{dominio}\{nome}");
    }

    public int? SessaoConsole()
    {
        var sessao = WTSGetActiveConsoleSessionId();
        return sessao == SemSessao ? null : (int)sessao;
    }

    public Task<RespostaAceite> PerguntarAsync(int sessaoId, string titulo, string mensagem, TimeSpan limite, CancellationToken ct) =>
        // WTSSendMessage bloqueia até a resposta ou o tempo limite: roda fora do pool de I/O.
        Task.Factory.StartNew(() =>
        {
            if (!WTSSendMessageW(0, (uint)sessaoId, titulo, (uint)titulo.Length * 2, mensagem, (uint)mensagem.Length * 2,
                    MbYesNo | MbIconQuestion | MbDefButton2 | MbTopmost | MbSetForeground, (uint)limite.TotalSeconds, out var resposta, bWait: true))
            {
                throw new InvalidOperationException($"Não foi possível mostrar o pedido de acesso (erro {Marshal.GetLastPInvokeError()}).");
            }

            return resposta switch
            {
                IdYes => RespostaAceite.Permitido,
                IdTimeout => RespostaAceite.SemResposta,
                _ => RespostaAceite.Negado,
            };
        }, ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static string? Consultar(uint sessao, int classe)
    {
        if (!WTSQuerySessionInformationW(0, sessao, classe, out var buffer, out _))
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(buffer);
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    private const uint SemSessao = 0xFFFF_FFFF;
    private const int WtsUserName = 5, WtsDomainName = 7;
    private const uint MbYesNo = 0x4, MbIconQuestion = 0x20, MbDefButton2 = 0x100, MbTopmost = 0x40000, MbSetForeground = 0x10000;
    private const int IdYes = 6, IdTimeout = 32000;

    [LibraryImport("kernel32.dll")]
    private static partial uint WTSGetActiveConsoleSessionId();

    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSQuerySessionInformationW(nint servidor, uint sessao, int classe, out nint buffer, out uint bytes);

    [LibraryImport("wtsapi32.dll")]
    private static partial void WTSFreeMemory(nint memoria);

    [LibraryImport("wtsapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSSendMessageW(nint servidor, uint sessao, string titulo, uint tamanhoTitulo,
        string mensagem, uint tamanhoMensagem, uint estilo, uint segundos, out int resposta, [MarshalAs(UnmanagedType.Bool)] bool bWait);
}
