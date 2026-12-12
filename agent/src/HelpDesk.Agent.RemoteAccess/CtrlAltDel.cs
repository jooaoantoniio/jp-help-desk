using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace HelpDesk.Agent.RemoteAccess;

/// <summary>Ctrl+Alt+Del no computador (abstração para testes).</summary>
public interface ICtrlAltDel
{
    /// <returns><c>null</c> se foi enviado; senão, o motivo de não ter sido.</returns>
    string? Enviar();
}

/// <summary>
/// A sequência Ctrl+Alt+Del (SAS) não pode ser injetada com <c>SendInput</c>: o Windows a reserva para o teclado
/// físico. A exceção é <c>SendSAS</c>, chamada por um <b>serviço</b> como SYSTEM e só se a política
/// <c>SoftwareSASGeneration</c> permitir serviços — política que o instalador liga apenas junto com a trava do
/// acesso não assistido (ADR-018, 4b). Por isso roda no serviço, nunca no helper.
/// </summary>
public sealed partial class CtrlAltDelWindows(PoliticaCtrlAltDel politica) : ICtrlAltDel
{
    public string? Enviar()
    {
        using (var identidade = WindowsIdentity.GetCurrent())
        {
            if (!identidade.IsSystem)
            {
                return "Ctrl+Alt+Del só funciona com o agente instalado como serviço.";
            }
        }

        if (!politica.PermiteServicos())
        {
            return "A política do Windows não permite Ctrl+Alt+Del por serviços (SoftwareSASGeneration): ela é ligada junto com o acesso não assistido.";
        }

        SendSAS(asUser: false);
        return null;
    }

    [LibraryImport("sas.dll")]
    private static partial void SendSAS([MarshalAs(UnmanagedType.Bool)] bool asUser);
}

/// <summary>
/// Política <c>HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System\SoftwareSASGeneration</c>: quem pode
/// gerar Ctrl+Alt+Del por software. 0/ausente = ninguém; 1 = serviços; 2 = programas de acessibilidade; 3 = os dois.
/// </summary>
/// <remarks>
/// Ligar acrescenta "serviços" ao que já houver (0→1, 2→3); desligar tira só isso (1→apaga, 3→2). Assim a parte de
/// acessibilidade, se alguém a ligou, fica como estava. Limitação: se um administrador já tinha ligado "serviços" por
/// conta própria, desligar a trava (ou desinstalar) também o desliga.
/// </remarks>
public sealed class PoliticaCtrlAltDel(RegistryKey raiz, string caminho = PoliticaCtrlAltDel.CaminhoPadrao)
{
    public const string CaminhoPadrao = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";
    public const string NomeValor = "SoftwareSASGeneration";
    private const int Servicos = 1;

    /// <summary>A política real da máquina (exige administrador para alterar).</summary>
    public static PoliticaCtrlAltDel DaMaquina() => new(Registry.LocalMachine);

    /// <summary>Valor atual (0 se ausente ou fora do formato).</summary>
    public int Valor()
    {
        using var chave = raiz.OpenSubKey(caminho);
        return chave?.GetValue(NomeValor) is int valor ? valor : 0;
    }

    public bool PermiteServicos() => (Valor() & Servicos) != 0;

    /// <summary>Liga ou desliga "serviços podem gerar Ctrl+Alt+Del".</summary>
    /// <returns>Texto do que aconteceu, para a saída do comando.</returns>
    public string Aplicar(bool liberado)
    {
        var atual = Valor();
        if (liberado)
        {
            if ((atual & Servicos) != 0)
            {
                return "Ctrl+Alt+Del remoto: já permitido pela política do Windows.";
            }

            using var chave = raiz.CreateSubKey(caminho, writable: true);
            chave.SetValue(NomeValor, (atual & 2) | Servicos, RegistryValueKind.DWord);
            return "Ctrl+Alt+Del remoto: política do Windows ligada (SoftwareSASGeneration, serviços).";
        }

        if ((atual & Servicos) == 0)
        {
            return "Ctrl+Alt+Del remoto: política do Windows já desligada.";
        }

        using (var chave = raiz.OpenSubKey(caminho, writable: true)!)
        {
            var resto = atual & 2;
            if (resto == 0)
            {
                chave.DeleteValue(NomeValor, throwOnMissingValue: false);
            }
            else
            {
                chave.SetValue(NomeValor, resto, RegistryValueKind.DWord);
            }
        }
        return "Ctrl+Alt+Del remoto: política do Windows desligada.";
    }
}
