namespace JpHelpDesk.Api.Models;

/// <summary>
/// Token de instalação criado por um ADMIN e informado ao instalador do agente.
/// Somente o hash SHA-256 é armazenado: o valor é exibido uma única vez, na criação.
/// </summary>
public class TokenRegistroAgente
{
    public int Id { get; set; }

    public string Descricao { get; set; } = string.Empty;

    /// <summary>SHA-256 do token (hex). Tokens têm 256 bits aleatórios, então hash simples basta.</summary>
    public string HashToken { get; set; } = string.Empty;

    /// <summary>Primeiros caracteres do token, para o administrador identificá-lo na lista.</summary>
    public string Prefixo { get; set; } = string.Empty;

    public int UsosMaximos { get; set; }
    public int Usos { get; set; }

    public DateTimeOffset CriadoEm { get; set; }
    public DateTimeOffset ExpiraEm { get; set; }
    public DateTimeOffset? RevogadoEm { get; set; }

    public int CriadoPorId { get; set; }
    public Usuario CriadoPor { get; set; } = null!;

    public bool EstaValido(DateTimeOffset agora) =>
        RevogadoEm is null && ExpiraEm > agora && Usos < UsosMaximos;
}
