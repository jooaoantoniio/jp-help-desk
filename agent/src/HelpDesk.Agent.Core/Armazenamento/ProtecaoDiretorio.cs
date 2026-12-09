using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace HelpDesk.Agent.Core.Armazenamento;

/// <summary>
/// Restringe a pasta de dados do agente (configuração com o token de instalação, estado e logs)
/// a SYSTEM e Administradores, sem herdar permissões da pasta-mãe (em %ProgramData%, "Usuários"
/// teria leitura por herança).
/// </summary>
[SupportedOSPlatform("windows")]
public static class ProtecaoDiretorio
{
    private static readonly SecurityIdentifier Sistema = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Administradores = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    public static void Aplicar(string diretorio)
    {
        var info = Directory.CreateDirectory(diretorio);

        var seguranca = new DirectorySecurity();
        // Quebra a herança e descarta as regras herdadas.
        seguranca.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var sid in new[] { Sistema, Administradores })
        {
            seguranca.AddAccessRule(new FileSystemAccessRule(
                sid,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
        }

        info.SetAccessControl(seguranca);
    }

    /// <summary>True se somente SYSTEM e Administradores têm acesso e a herança está desligada.</summary>
    public static bool EstaProtegido(string diretorio)
    {
        var seguranca = new DirectoryInfo(diretorio).GetAccessControl();
        if (!seguranca.AreAccessRulesProtected)
        {
            return false;
        }

        var regras = seguranca.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>();
        return regras.All(r => r.AccessControlType == AccessControlType.Allow
            && (r.IdentityReference.Equals(Sistema) || r.IdentityReference.Equals(Administradores)));
    }
}
