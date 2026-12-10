using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using HelpDesk.Agent.Core.Contratos;
using Microsoft.Win32;

namespace HelpDesk.Agent.Inventory;

/// <summary>Valores brutos de uma subchave Uninstall do registro.</summary>
internal sealed record EntradaDesinstalacao(
    object? DisplayName,
    object? DisplayVersion,
    object? Publisher,
    object? InstallDate,
    object? SystemComponent,
    object? ParentKeyName,
    object? ReleaseType);

/// <summary>
/// Programas instalados a partir das chaves Uninstall — a mesma fonte da tela "Aplicativos instalados".
/// Nunca usar Win32_Product: consultá-lo faz o Windows Installer verificar (e até reparar) todos os
/// pacotes MSI da máquina, o que é lento e gera eventos de reconfiguração (ADR-013).
/// </summary>
internal static partial class Softwares
{
    private const string CaminhoUninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public const string EscopoMaquina = "Máquina";
    public const string EscopoUsuario = "Usuário";

    /// <summary>
    /// Regra de exibição: o que a tela de aplicativos do Windows esconde, escondemos também
    /// (componentes de sistema, atualizações/hotfixes e entradas "filhas" de outro produto).
    /// </summary>
    public static SoftwareInventario? Converter(EntradaDesinstalacao e, string escopo, string? arquitetura)
    {
        var nome = Normalizacao.Texto(e.DisplayName, LimitesInventario.TamanhoTexto);
        if (nome is null
            || e.SystemComponent is int and 1
            || Normalizacao.Texto(e.ParentKeyName, LimitesInventario.TamanhoTexto) is not null
            || Normalizacao.Texto(e.ReleaseType, LimitesInventario.TamanhoTextoCurto) is { } tipo
                && (tipo.Contains("Update", StringComparison.OrdinalIgnoreCase) || tipo.Contains("Hotfix", StringComparison.OrdinalIgnoreCase))
            || AtualizacaoKb().IsMatch(nome))
        {
            return null;
        }

        return new SoftwareInventario(
            nome,
            Normalizacao.Texto(e.DisplayVersion, LimitesInventario.TamanhoTextoCurto),
            Normalizacao.Texto(e.Publisher, LimitesInventario.TamanhoTexto),
            Normalizacao.DataInstalacao(e.InstallDate),
            escopo,
            arquitetura);
    }

    /// <summary>Remove duplicatas (mesmo produto registrado duas vezes) e ordena por nome.</summary>
    public static List<SoftwareInventario> Consolidar(IEnumerable<SoftwareInventario> itens) =>
    [
        .. itens
            .DistinctBy(s => (s.Nome.ToUpperInvariant(), s.Versao, s.Escopo, s.Arquitetura))
            .OrderBy(s => s.Nome, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(s => s.Versao, StringComparer.Ordinal)
            .Take(LimitesInventario.MaximoSoftwares)
    ];

    /// <summary>"Atualização de Segurança para Microsoft Windows (KB5001234)" e afins.</summary>
    [GeneratedRegex(@"\(KB\d{6,8}\)|^KB\d{6,8}$", RegexOptions.IgnoreCase)]
    private static partial Regex AtualizacaoKb();

    // ---------- Leitura do registro ----------

    [SupportedOSPlatform("windows")]
    public static List<SoftwareInventario> Ler()
    {
        var itens = new List<SoftwareInventario>();

        // Programas para todos os usuários: visão de 64 bits e a de 32 bits (WOW6432Node).
        foreach (var (visao, arquitetura) in new[] { (RegistryView.Registry64, "64 bits"), (RegistryView.Registry32, "32 bits") })
        {
            using var raiz = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, visao);
            LerChave(raiz, CaminhoUninstall, EscopoMaquina, arquitetura, itens);
        }

        // Programas instalados só para um usuário (ex.: VS Code "User Installer", Teams pessoal).
        // Só aparecem perfis carregados — usuários logados ou com serviço rodando na conta deles.
        using var usuarios = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64);
        foreach (var sid in usuarios.GetSubKeyNames().Where(EhPerfilDeUsuario))
        {
            LerChave(usuarios, $@"{sid}\{CaminhoUninstall}", EscopoUsuario, null, itens);
        }

        return Consolidar(itens);
    }

    /// <summary>Contas de pessoas (S-1-5-21-...), sem a colmeia de classes "_Classes".</summary>
    internal static bool EhPerfilDeUsuario(string sid) =>
        sid.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase) && !sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase);

    [SupportedOSPlatform("windows")]
    private static void LerChave(RegistryKey raiz, string caminho, string escopo, string? arquitetura, List<SoftwareInventario> destino)
    {
        using var chave = raiz.OpenSubKey(caminho);
        if (chave is null)
        {
            return;
        }

        foreach (var nome in chave.GetSubKeyNames())
        {
            using var item = chave.OpenSubKey(nome);
            if (item is null)
            {
                continue;
            }

            var entrada = new EntradaDesinstalacao(
                item.GetValue("DisplayName"),
                item.GetValue("DisplayVersion"),
                item.GetValue("Publisher"),
                item.GetValue("InstallDate"),
                item.GetValue("SystemComponent"),
                item.GetValue("ParentKeyName"),
                item.GetValue("ReleaseType"));

            if (Converter(entrada, escopo, arquitetura) is { } software)
            {
                destino.Add(software);
            }
        }
    }
}
