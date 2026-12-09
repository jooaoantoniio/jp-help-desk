using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HelpDesk.Agent.Core.Contratos;
using Microsoft.Win32;

namespace HelpDesk.Agent.Core.Sistema;

public interface IInformacoesSistema
{
    IdentificacaoAgente Obter();
}

/// <summary>
/// Identificação do Windows a partir do registro (HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion),
/// sem WMI: funciona igual em Desktop Experience e Server Core, e não depende de sessão gráfica.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class InformacoesWindows(string versaoAgente) : IInformacoesSistema
{
    /// <summary>Primeiro build do Windows 11 (o registro continua dizendo "Windows 10" em ProductName).</summary>
    private const int PrimeiroBuildWindows11 = 22000;

    public IdentificacaoAgente Obter()
    {
        using var raiz = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var versao = raiz.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");

        var build = int.TryParse(versao?.GetValue("CurrentBuildNumber") as string, out var b) ? b : Environment.OSVersion.Version.Build;
        var ubr = versao?.GetValue("UBR") is int u ? u : 0;
        var tipoInstalacao = versao?.GetValue("InstallationType") as string ?? "Desconhecido";
        var displayVersion = versao?.GetValue("DisplayVersion") as string;

        return new IdentificacaoAgente(
            Hostname: Limitar(Dns.GetHostName(), 255),
            Dominio: Dominio(),
            SistemaOperacional: Limitar(NomeProduto(versao?.GetValue("ProductName") as string, build, tipoInstalacao), 200),
            VersaoSistema: Limitar($"{Environment.OSVersion.Version.Major}.{Environment.OSVersion.Version.Minor}.{build}.{ubr}"
                + (string.IsNullOrWhiteSpace(displayVersion) ? string.Empty : $" ({displayVersion})"), 50),
            TipoInstalacao: Limitar(tipoInstalacao, 30),
            Arquitetura: RuntimeInformation.OSArchitecture.ToString(),
            VersaoAgente: Limitar(versaoAgente, 50));
    }

    internal static string NomeProduto(string? productName, int build, string tipoInstalacao)
    {
        var nome = string.IsNullOrWhiteSpace(productName) ? "Microsoft Windows" : productName.Trim();
        // Particularidade conhecida: no Windows 11 o ProductName ainda é "Windows 10 ...".
        if (tipoInstalacao == "Client" && build >= PrimeiroBuildWindows11 && nome.Contains("Windows 10", StringComparison.Ordinal))
        {
            nome = nome.Replace("Windows 10", "Windows 11", StringComparison.Ordinal);
        }

        return nome.StartsWith("Microsoft ", StringComparison.Ordinal) ? nome : "Microsoft " + nome;
    }

    private static string? Dominio()
    {
        var dominio = IPGlobalProperties.GetIPGlobalProperties().DomainName;
        return string.IsNullOrWhiteSpace(dominio) ? null : Limitar(dominio, 255);
    }

    private static string Limitar(string texto, int maximo) => texto.Length > maximo ? texto[..maximo] : texto;
}
