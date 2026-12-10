using JpHelpDesk.Api.Models;

namespace JpHelpDesk.Api.DTOs.Dispositivos;

/// <summary>Inventário do dispositivo exibido no HelpDesk Web.</summary>
public record InventarioResponse(
    DateTimeOffset ColetadoEm,
    DateTimeOffset RecebidoEm,
    HardwareResponse Hardware,
    IReadOnlyList<SessaoUsuarioResponse> Usuarios,
    IReadOnlyList<DiscoResponse> Discos,
    IReadOnlyList<VolumeResponse> Volumes,
    IReadOnlyList<RedeResponse> Redes,
    IReadOnlyList<SoftwareResponse> Softwares)
{
    public static InventarioResponse FromEntity(InventarioDispositivo i) => new(
        i.ColetadoEm,
        i.RecebidoEm,
        new HardwareResponse(i.Fabricante, i.Modelo, i.NumeroSerie, i.Processador, i.NucleosFisicos, i.ProcessadoresLogicos, i.MemoriaTotalBytes),
        [.. i.Sessoes.Select(s => new SessaoUsuarioResponse(s.Usuario, s.TipoSessao, s.Ativa))],
        [.. i.Discos.Select(d => new DiscoResponse(d.Modelo, d.TamanhoBytes, d.TipoMidia, d.Barramento))],
        [.. i.Volumes.OrderBy(v => v.Letra).Select(v => new VolumeResponse(v.Letra, v.Rotulo, v.SistemaArquivos, v.TamanhoBytes, v.LivreBytes))],
        [.. i.Redes.Select(r => new RedeResponse(r.Nome, r.Descricao, r.Mac, r.Ipv4, r.Ipv6, r.Gateways, r.VelocidadeMbps))],
        [.. i.Softwares.OrderBy(s => s.Nome).Select(s => new SoftwareResponse(s.Nome, s.Versao, s.Fabricante, s.InstaladoEm, s.Escopo, s.Arquitetura))]);
}

public record HardwareResponse(
    string? Fabricante,
    string? Modelo,
    string? NumeroSerie,
    string? Processador,
    int? NucleosFisicos,
    int? ProcessadoresLogicos,
    long? MemoriaTotalBytes);

public record SessaoUsuarioResponse(string Usuario, string TipoSessao, bool Ativa);

public record DiscoResponse(string Modelo, long TamanhoBytes, string? TipoMidia, string? Barramento);

public record VolumeResponse(string Letra, string? Rotulo, string? SistemaArquivos, long TamanhoBytes, long LivreBytes);

public record RedeResponse(
    string Nome,
    string Descricao,
    string? Mac,
    IReadOnlyList<string> Ipv4,
    IReadOnlyList<string> Ipv6,
    IReadOnlyList<string> Gateways,
    long? VelocidadeMbps);

public record SoftwareResponse(string Nome, string? Versao, string? Fabricante, DateOnly? InstaladoEm, string Escopo, string? Arquitetura);
