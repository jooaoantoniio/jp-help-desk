namespace JpHelpDesk.Api.Models;

/// <summary>
/// Registro de log enviado pelo agente (somente avisos e erros: o log completo fica na máquina).
/// </summary>
public class LogAgente
{
    public long Id { get; set; }

    public Guid DispositivoId { get; set; }
    public Dispositivo Dispositivo { get; set; } = null!;

    /// <summary>"WARNING", "ERROR" ou "CRITICAL".</summary>
    public string Nivel { get; set; } = string.Empty;

    public string Origem { get; set; } = string.Empty;
    public string Mensagem { get; set; } = string.Empty;

    /// <summary>Momento do evento no relógio do agente.</summary>
    public DateTimeOffset OcorridoEm { get; set; }

    /// <summary>Momento em que o servidor recebeu o registro.</summary>
    public DateTimeOffset RecebidoEm { get; set; }
}
