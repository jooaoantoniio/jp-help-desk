namespace HelpDesk.Agent.Core.Contratos;

// Inventário do computador (Fase 2). Enviado por POST api/agentes/inventario com o token do agente.
// O servidor guarda só a fotografia mais recente (ADR-013). Campos de hardware são opcionais:
// máquinas virtuais e alguns fabricantes deixam fabricante/modelo/número de série vazios ou genéricos.

/// <summary>Fotografia completa do computador num instante.</summary>
public record InventarioAgente(
    DateTimeOffset ColetadoEm,
    HardwareInventario Hardware,
    IReadOnlyList<SessaoUsuarioInventario> Usuarios,
    IReadOnlyList<DiscoInventario> Discos,
    IReadOnlyList<VolumeInventario> Volumes,
    IReadOnlyList<RedeInventario> Redes,
    IReadOnlyList<SoftwareInventario> Softwares);

public record HardwareInventario(
    string? Fabricante,
    string? Modelo,
    string? NumeroSerie,
    string? Processador,
    int? NucleosFisicos,
    int? ProcessadoresLogicos,
    long? MemoriaTotalBytes);

/// <summary>Sessão de usuário aberta no Windows (console ou Área de Trabalho Remota).</summary>
/// <param name="Usuario">DOMINIO\usuario.</param>
/// <param name="TipoSessao">"Console", "Remota" (Área de Trabalho Remota) ou "Desconhecida" (sessão desconectada).</param>
/// <param name="Ativa">False quando a sessão está desconectada (usuário saiu sem fazer logoff).</param>
public record SessaoUsuarioInventario(string Usuario, string TipoSessao, bool Ativa);

/// <summary>Disco físico.</summary>
/// <param name="TipoMidia">"SSD", "HDD" ou null (desconhecido, comum em máquinas virtuais).</param>
/// <param name="Barramento">Ex.: "NVMe", "SATA", "USB".</param>
public record DiscoInventario(string Modelo, long TamanhoBytes, string? TipoMidia, string? Barramento);

/// <summary>Volume com letra de unidade (o que o usuário vê como "C:", "D:").</summary>
public record VolumeInventario(string Letra, string? Rotulo, string? SistemaArquivos, long TamanhoBytes, long LivreBytes);

/// <summary>Placa de rede ativa (física ou Wi-Fi; virtuais e loopback ficam de fora).</summary>
public record RedeInventario(
    string Nome,
    string Descricao,
    string? Mac,
    IReadOnlyList<string> Ipv4,
    IReadOnlyList<string> Ipv6,
    IReadOnlyList<string> Gateways,
    long? VelocidadeMbps);

/// <summary>Programa instalado (chaves Uninstall do registro).</summary>
/// <param name="Escopo">"Máquina" (todos os usuários) ou "Usuário" (instalado só para quem está logado).</param>
/// <param name="Arquitetura">"64 bits", "32 bits" ou null (instalações por usuário não fazem essa separação no registro).</param>
public record SoftwareInventario(
    string Nome,
    string? Versao,
    string? Fabricante,
    DateOnly? InstaladoEm,
    string Escopo,
    string? Arquitetura);

/// <summary>Limites aceitos pelo servidor (o agente corta antes de enviar).</summary>
public static class LimitesInventario
{
    public const int MaximoUsuarios = 64;
    public const int MaximoDiscos = 32;
    public const int MaximoVolumes = 64;
    public const int MaximoRedes = 32;
    public const int MaximoEnderecosPorRede = 16;
    public const int MaximoSoftwares = 3000;

    public const int TamanhoTextoCurto = 100;
    public const int TamanhoTexto = 255;

    /// <summary>Tamanho máximo do corpo JSON aceito pelo endpoint (bytes).</summary>
    public const int TamanhoMaximoCorpo = 2 * 1024 * 1024;
}
