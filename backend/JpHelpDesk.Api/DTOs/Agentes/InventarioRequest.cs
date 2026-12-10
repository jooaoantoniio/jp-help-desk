using System.ComponentModel.DataAnnotations;
using JpHelpDesk.Api.DTOs.Common;

namespace JpHelpDesk.Api.DTOs.Agentes;

// Inventário enviado pelo Windows Agent (espelho de HelpDesk.Agent.Core.Contratos.InventarioAgente).
// O agente roda numa máquina que o servidor não controla: quantidades e tamanhos são todos limitados aqui.
// O [ApiController] valida também os objetos e as listas aninhadas.

public class InventarioRequest
{
    [Required(ErrorMessage = "A data da coleta é obrigatória.")]
    public DateTimeOffset? ColetadoEm { get; set; }

    [Required(ErrorMessage = "O hardware é obrigatório.")]
    public HardwareRequest? Hardware { get; set; }

    [Required, MaxLength(64, ErrorMessage = "No máximo 64 sessões de usuário.")]
    public List<SessaoUsuarioRequest> Usuarios { get; set; } = [];

    [Required, MaxLength(32, ErrorMessage = "No máximo 32 discos.")]
    public List<DiscoRequest> Discos { get; set; } = [];

    [Required, MaxLength(64, ErrorMessage = "No máximo 64 volumes.")]
    public List<VolumeRequest> Volumes { get; set; } = [];

    [Required, MaxLength(32, ErrorMessage = "No máximo 32 placas de rede.")]
    public List<RedeRequest> Redes { get; set; } = [];

    [Required, MaxLength(3000, ErrorMessage = "No máximo 3000 programas.")]
    public List<SoftwareRequest> Softwares { get; set; } = [];
}

public class HardwareRequest
{
    [StringLength(255)] public string? Fabricante { get; set; }
    [StringLength(255)] public string? Modelo { get; set; }
    [StringLength(100)] public string? NumeroSerie { get; set; }
    [StringLength(255)] public string? Processador { get; set; }
    [Range(1, 4096)] public int? NucleosFisicos { get; set; }
    [Range(1, 8192)] public int? ProcessadoresLogicos { get; set; }
    [Range(1, long.MaxValue)] public long? MemoriaTotalBytes { get; set; }
}

public class SessaoUsuarioRequest
{
    [Required, TamanhoTexto(100)] public string Usuario { get; set; } = string.Empty;
    [Required, TamanhoTexto(20)] public string TipoSessao { get; set; } = string.Empty;
    public bool Ativa { get; set; }
}

public class DiscoRequest
{
    [Required, TamanhoTexto(255)] public string Modelo { get; set; } = string.Empty;
    [Range(0, long.MaxValue)] public long TamanhoBytes { get; set; }
    [StringLength(10)] public string? TipoMidia { get; set; }
    [StringLength(100)] public string? Barramento { get; set; }
}

public class VolumeRequest
{
    [Required, TamanhoTexto(10)] public string Letra { get; set; } = string.Empty;
    [StringLength(100)] public string? Rotulo { get; set; }
    [StringLength(100)] public string? SistemaArquivos { get; set; }
    [Range(0, long.MaxValue)] public long TamanhoBytes { get; set; }
    [Range(0, long.MaxValue)] public long LivreBytes { get; set; }
}

public class RedeRequest
{
    [Required, TamanhoTexto(255)] public string Nome { get; set; } = string.Empty;
    [StringLength(255)] public string Descricao { get; set; } = string.Empty;
    [StringLength(17)] public string? Mac { get; set; }

    // Cada endereço é conferido com IPAddress.TryParse no serviço (inválidos são descartados).
    [MaxLength(16)] public List<string> Ipv4 { get; set; } = [];
    [MaxLength(16)] public List<string> Ipv6 { get; set; } = [];
    [MaxLength(16)] public List<string> Gateways { get; set; } = [];

    [Range(0, long.MaxValue)] public long? VelocidadeMbps { get; set; }
}

public class SoftwareRequest
{
    [Required, TamanhoTexto(255)] public string Nome { get; set; } = string.Empty;
    [StringLength(100)] public string? Versao { get; set; }
    [StringLength(255)] public string? Fabricante { get; set; }
    public DateOnly? InstaladoEm { get; set; }
    [Required, TamanhoTexto(20)] public string Escopo { get; set; } = string.Empty;
    [StringLength(10)] public string? Arquitetura { get; set; }
}
