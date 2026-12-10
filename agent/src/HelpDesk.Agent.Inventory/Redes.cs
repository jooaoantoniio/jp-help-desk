using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using HelpDesk.Agent.Core.Contratos;

namespace HelpDesk.Agent.Inventory;

/// <summary>Dados brutos de uma placa de rede (separados de NetworkInterface para testar a regra).</summary>
internal sealed record PlacaRede(
    string Nome,
    string Descricao,
    NetworkInterfaceType Tipo,
    OperationalStatus Situacao,
    byte[] Mac,
    IReadOnlyList<IPAddress> Enderecos,
    IReadOnlyList<IPAddress> Gateways,
    long VelocidadeBitsPorSegundo);

internal static class Redes
{
    /// <summary>
    /// Entra a placa ligada que tenha pelo menos um endereço utilizável. Não filtramos "virtuais" pelo nome:
    /// num host Hyper-V o IP real fica na placa "vEthernet", que é virtual.
    /// </summary>
    public static RedeInventario? Converter(PlacaRede placa)
    {
        if (placa.Situacao != OperationalStatus.Up
            || placa.Tipo is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
        {
            return null;
        }

        var ipv4 = placa.Enderecos
            .Where(ip => ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip) && !EhApipa(ip))
            .Select(Texto)
            .Take(LimitesInventario.MaximoEnderecosPorRede)
            .ToList();

        // IPv6 de link local (fe80::) existe em toda placa e não ajuda o técnico a achar a máquina.
        var ipv6 = placa.Enderecos
            .Where(ip => ip.AddressFamily == AddressFamily.InterNetworkV6 && !ip.IsIPv6LinkLocal && !IPAddress.IsLoopback(ip))
            .Select(Texto)
            .Take(LimitesInventario.MaximoEnderecosPorRede)
            .ToList();

        if (ipv4.Count == 0 && ipv6.Count == 0)
        {
            return null;
        }

        // Gateway IPv6 costuma ser o endereço de link local do roteador (fe80::...) — esse fica.
        var gateways = placa.Gateways
            .Where(ip => !ip.Equals(IPAddress.Any) && !ip.Equals(IPAddress.IPv6Any))
            .Select(Texto)
            .Distinct()
            .Take(LimitesInventario.MaximoEnderecosPorRede)
            .ToList();

        return new RedeInventario(
            Normalizacao.Texto(placa.Nome, LimitesInventario.TamanhoTexto) ?? "(sem nome)",
            Normalizacao.Texto(placa.Descricao, LimitesInventario.TamanhoTexto) ?? string.Empty,
            Normalizacao.Mac(placa.Mac),
            ipv4,
            ipv6,
            gateways,
            placa.VelocidadeBitsPorSegundo > 0 ? placa.VelocidadeBitsPorSegundo / 1_000_000 : null);
    }

    /// <summary>
    /// Endereço sem o índice de zona ("fe80::1%16" → "fe80::1"): o %16 é o número da placa nesta máquina
    /// e não significa nada para quem lê o inventário em outro computador.
    /// </summary>
    internal static string Texto(IPAddress ip) =>
        ip.AddressFamily == AddressFamily.InterNetworkV6 ? new IPAddress(ip.GetAddressBytes()).ToString() : ip.ToString();

    /// <summary>169.254.x.x: o Windows atribui sozinho quando o DHCP não respondeu — não é um IP útil.</summary>
    private static bool EhApipa(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return b[0] == 169 && b[1] == 254;
    }

    public static List<RedeInventario> Ler() =>
    [
        .. NetworkInterface.GetAllNetworkInterfaces()
            .Select(Ler)
            .Select(Converter)
            .OfType<RedeInventario>()
            .Take(LimitesInventario.MaximoRedes)
    ];

    private static PlacaRede Ler(NetworkInterface n)
    {
        var propriedades = n.GetIPProperties();
        return new PlacaRede(
            n.Name,
            n.Description,
            n.NetworkInterfaceType,
            n.OperationalStatus,
            n.GetPhysicalAddress().GetAddressBytes(),
            [.. propriedades.UnicastAddresses.Select(u => u.Address)],
            [.. propriedades.GatewayAddresses.Select(g => g.Address)],
            n.Speed);
    }
}
