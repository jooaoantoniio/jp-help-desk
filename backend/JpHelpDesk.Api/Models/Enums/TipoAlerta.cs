namespace JpHelpDesk.Api.Models.Enums;

/// <summary>
/// Situação que dispara um alerta (Remote Management, Fase 5d — ADR-020). Cada tipo tem uma regra global.
/// </summary>
public enum TipoAlerta
{
    /// <summary>Computador sem contato com o servidor.</summary>
    Offline,

    /// <summary>CPU acima do limite.</summary>
    Cpu,

    /// <summary>Memória (RAM) acima do limite.</summary>
    Memoria,

    /// <summary>Volume mais cheio acima do limite.</summary>
    Disco,

    /// <summary>Serviço monitorado fora de execução.</summary>
    Servico
}
