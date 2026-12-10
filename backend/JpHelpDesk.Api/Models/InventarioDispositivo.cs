namespace JpHelpDesk.Api.Models;

/// <summary>
/// Fotografia mais recente do hardware e software de um dispositivo (Remote Management, Fase 2).
/// Substituída inteira a cada inventário recebido; o histórico de mudanças fica para a Fase 5 (ADR-013).
/// </summary>
/// <remarks>
/// As listas são "owned types" do EF Core (equivalente a @ElementCollection/@Embeddable do JPA):
/// existem só dentro do inventário, cada uma em sua tabela, e somem junto com ele.
/// </remarks>
public class InventarioDispositivo
{
    /// <summary>Chave primária e estrangeira ao mesmo tempo (relação 1:1 com o dispositivo).</summary>
    public Guid DispositivoId { get; set; }
    public Dispositivo Dispositivo { get; set; } = null!;

    /// <summary>Quando o agente coletou (relógio da máquina).</summary>
    public DateTimeOffset ColetadoEm { get; set; }

    /// <summary>Quando o servidor recebeu.</summary>
    public DateTimeOffset RecebidoEm { get; set; }

    public string? Fabricante { get; set; }
    public string? Modelo { get; set; }
    public string? NumeroSerie { get; set; }
    public string? Processador { get; set; }
    public int? NucleosFisicos { get; set; }
    public int? ProcessadoresLogicos { get; set; }
    public long? MemoriaTotalBytes { get; set; }

    public List<SessaoUsuarioInventario> Sessoes { get; set; } = [];
    public List<DiscoInventario> Discos { get; set; } = [];
    public List<VolumeInventario> Volumes { get; set; } = [];
    public List<RedeInventario> Redes { get; set; } = [];
    public List<SoftwareInventario> Softwares { get; set; } = [];
}

/// <summary>Usuário com sessão aberta no Windows.</summary>
public class SessaoUsuarioInventario
{
    /// <summary>DOMINIO\usuario.</summary>
    public string Usuario { get; set; } = string.Empty;

    /// <summary>"Console", "Remota" ou "Desconhecida".</summary>
    public string TipoSessao { get; set; } = string.Empty;

    public bool Ativa { get; set; }
}

public class DiscoInventario
{
    public string Modelo { get; set; } = string.Empty;
    public long TamanhoBytes { get; set; }

    /// <summary>"SSD", "HDD", "SCM" ou null.</summary>
    public string? TipoMidia { get; set; }

    public string? Barramento { get; set; }
}

public class VolumeInventario
{
    /// <summary>Ex.: "C:".</summary>
    public string Letra { get; set; } = string.Empty;

    public string? Rotulo { get; set; }
    public string? SistemaArquivos { get; set; }
    public long TamanhoBytes { get; set; }
    public long LivreBytes { get; set; }
}

public class RedeInventario
{
    public string Nome { get; set; } = string.Empty;
    public string Descricao { get; set; } = string.Empty;
    public string? Mac { get; set; }

    // Listas de texto: o EF Core grava como JSON numa coluna (primitive collections).
    public List<string> Ipv4 { get; set; } = [];
    public List<string> Ipv6 { get; set; } = [];
    public List<string> Gateways { get; set; } = [];

    public long? VelocidadeMbps { get; set; }
}

public class SoftwareInventario
{
    public string Nome { get; set; } = string.Empty;
    public string? Versao { get; set; }
    public string? Fabricante { get; set; }
    public DateOnly? InstaladoEm { get; set; }

    /// <summary>"Máquina" ou "Usuário".</summary>
    public string Escopo { get; set; } = string.Empty;

    /// <summary>"64 bits", "32 bits" ou null.</summary>
    public string? Arquitetura { get; set; }
}
