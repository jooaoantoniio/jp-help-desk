namespace JpHelpDesk.Api.Models;

/// <summary>
/// Serviço do Windows que a equipe escolheu vigiar num computador (Fase 5d). Se ficar fora de execução pelo tempo da
/// regra <see cref="Enums.TipoAlerta.Servico"/>, abre um alerta. O estado é lido a cada minuto pela mesma lista de
/// serviços da 5a: o agente não ganhou nada novo para isso.
/// </summary>
public class ServicoMonitorado
{
    public int Id { get; set; }

    public Guid DispositivoId { get; set; }
    public Dispositivo Dispositivo { get; set; } = null!;

    /// <summary>Nome interno (ex.: Spooler).</summary>
    public string Nome { get; set; } = string.Empty;

    /// <summary>Nome mostrado no Windows quando foi escolhido (ex.: Spooler de Impressão).</summary>
    public string NomeExibicao { get; set; } = string.Empty;

    public DateTimeOffset CriadoEm { get; set; }
    public int CriadoPorId { get; set; }
    public Usuario CriadoPor { get; set; } = null!;

    /// <summary>Último estado lido (ex.: EM_EXECUCAO, PARADO) ou NAO_ENCONTRADO; nulo antes da primeira leitura.</summary>
    public string? UltimoEstado { get; set; }

    public DateTimeOffset? VerificadoEm { get; set; }

    /// <summary>Desde quando está fora de execução (nulo = rodando ou ainda não lido).</summary>
    public DateTimeOffset? ParadoDesde { get; set; }
}
