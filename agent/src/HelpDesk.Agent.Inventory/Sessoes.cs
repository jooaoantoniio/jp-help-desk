using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HelpDesk.Agent.Core.Contratos;

namespace HelpDesk.Agent.Inventory;

/// <summary>
/// Usuários com sessão aberta, pela API WTS (mesma fonte de "query user" e da aba Usuários do Gerenciador
/// de Tarefas). Diferente de Win32_ComputerSystem.UserName, que só mostra quem está no console, a WTS
/// enxerga as várias sessões de Área de Trabalho Remota de um Windows Server.
/// </summary>
internal static partial class Sessoes
{
    // WTS_CONNECTSTATE_CLASS
    internal const int EstadoAtivo = 0;
    internal const int EstadoDesconectado = 4;

    // WTS_INFO_CLASS
    private const int InfoUsuario = 5;
    private const int InfoNomeEstacao = 6;
    private const int InfoDominio = 7;

    /// <summary>Regra pura: sessão 0 (serviços) e sessões sem usuário ficam de fora.</summary>
    internal static SessaoUsuarioInventario? Converter(int sessaoId, string? usuario, string? dominio, string? estacao, int estado)
    {
        var nome = Normalizacao.Texto(usuario, LimitesInventario.TamanhoTextoCurto);
        if (sessaoId == 0 || nome is null || estado is not (EstadoAtivo or EstadoDesconectado))
        {
            return null;
        }

        var dom = Normalizacao.Texto(dominio, LimitesInventario.TamanhoTextoCurto);
        var est = Normalizacao.Texto(estacao, LimitesInventario.TamanhoTextoCurto);
        var tipo = est switch
        {
            "Console" => "Console",
            not null when est.StartsWith("RDP-", StringComparison.OrdinalIgnoreCase) => "Remota",
            // Sessão desconectada perde o nome da estação: não dá para saber se era console ou remota.
            _ => "Desconhecida"
        };

        return new SessaoUsuarioInventario(dom is null ? nome : $@"{dom}\{nome}", tipo, estado == EstadoAtivo);
    }

    [SupportedOSPlatform("windows")]
    public static List<SessaoUsuarioInventario> Ler()
    {
        var resultado = new List<SessaoUsuarioInventario>();
        if (!WTSEnumerateSessionsW(IntPtr.Zero, 0, 1, out var lista, out var quantidade))
        {
            throw new InvalidOperationException($"WTSEnumerateSessions falhou (erro {Marshal.GetLastPInvokeError()}).");
        }

        try
        {
            var tamanho = Marshal.SizeOf<InfoSessao>();
            for (var i = 0; i < quantidade && resultado.Count < LimitesInventario.MaximoUsuarios; i++)
            {
                var info = Marshal.PtrToStructure<InfoSessao>(lista + (i * tamanho));
                var sessao = Converter(info.SessaoId, Consultar(info.SessaoId, InfoUsuario), Consultar(info.SessaoId, InfoDominio),
                    Consultar(info.SessaoId, InfoNomeEstacao), info.Estado);
                if (sessao is not null)
                {
                    resultado.Add(sessao);
                }
            }
        }
        finally
        {
            WTSFreeMemory(lista);
        }

        return resultado;
    }

    private static string? Consultar(int sessaoId, int classe)
    {
        if (!WTSQuerySessionInformationW(IntPtr.Zero, sessaoId, classe, out var buffer, out _))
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

    [StructLayout(LayoutKind.Sequential)]
    private struct InfoSessao
    {
        public int SessaoId;
        public IntPtr NomeEstacao;
        public int Estado;
    }

    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSEnumerateSessionsW(IntPtr servidor, int reservado, int versao, out IntPtr sessoes, out int quantidade);

    [LibraryImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSQuerySessionInformationW(IntPtr servidor, int sessaoId, int classe, out IntPtr buffer, out int bytes);

    [LibraryImport("wtsapi32.dll")]
    private static partial void WTSFreeMemory(IntPtr memoria);
}
