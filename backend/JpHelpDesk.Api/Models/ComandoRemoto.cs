using JpHelpDesk.Api.Models.Enums;

namespace JpHelpDesk.Api.Models;

/// <summary>
/// Comando do terminal remoto (Remote Management, Fase 3 — ADR-014): quem pediu, em qual equipamento,
/// o quê, quando, por quê, como terminou e a saída. Cada execução é um registro (comandos avulsos).
/// </summary>
public class ComandoRemoto
{
    public Guid Id { get; set; }

    public Guid DispositivoId { get; set; }
    public Dispositivo Dispositivo { get; set; } = null!;

    /// <summary>Técnico que pediu a execução.</summary>
    public int UsuarioId { get; set; }
    public Usuario Usuario { get; set; } = null!;

    public ShellComando Shell { get; set; }

    /// <summary>Texto exato enviado ao agente.</summary>
    public string Comando { get; set; } = string.Empty;

    /// <summary>Justificativa obrigatória (ex.: "Chamado #123 — limpar fila de impressão").</summary>
    public string Motivo { get; set; } = string.Empty;

    public int TimeoutSegundos { get; set; }

    public StatusComando Status { get; set; }

    /// <summary>Código de saída do processo (só quando ele termina sozinho).</summary>
    public int? CodigoSaida { get; set; }

    /// <summary>Explicação do agente ou do servidor para falha, recusa ou interrupção.</summary>
    public string? Mensagem { get; set; }

    /// <summary>Total de caracteres de saída guardados (limite <see cref="LimitesComando.MaximoCaracteresSaida"/>).</summary>
    public int CaracteresSaida { get; set; }

    /// <summary>A saída passou do limite e o restante foi descartado (o processo continuou rodando).</summary>
    public bool SaidaTruncada { get; set; }

    /// <summary>Conexão do hub que recebeu o comando: se ela cair, o comando é marcado como interrompido.</summary>
    public string? ConexaoId { get; set; }

    public DateTimeOffset SolicitadoEm { get; set; }
    public DateTimeOffset? IniciadoEm { get; set; }
    public DateTimeOffset? FinalizadoEm { get; set; }

    public int? CanceladoPorId { get; set; }
    public Usuario? CanceladoPor { get; set; }
    public DateTimeOffset? CancelamentoSolicitadoEm { get; set; }

    public string? Ip { get; set; }

    public List<SaidaComando> Saidas { get; set; } = [];
}

/// <summary>Trecho de saída do comando, na ordem em que o agente enviou.</summary>
public class SaidaComando
{
    public long Id { get; set; }

    public Guid ComandoId { get; set; }

    /// <summary>Ordem do trecho (0, 1, 2…), numerada pelo agente.</summary>
    public int Sequencia { get; set; }

    public FluxoSaida Fluxo { get; set; }

    public string Texto { get; set; } = string.Empty;
}

/// <summary>Limites do terminal remoto (iguais no agente: HelpDesk.Agent.Core.Contratos.LimitesComando).</summary>
public static class LimitesComando
{
    public const int MaximoCaracteresComando = 8000;
    public const int MinimoCaracteresMotivo = 5;
    public const int MaximoCaracteresMotivo = 500;
    public const int TimeoutPadraoSegundos = 60;
    public const int TimeoutMinimoSegundos = 5;
    public const int TimeoutMaximoSegundos = 600;

    /// <summary>Saída guardada por comando: 1 Mi caracteres (o restante é descartado e o comando marcado como truncado).</summary>
    public const int MaximoCaracteresSaida = 1024 * 1024;

    /// <summary>Tamanho máximo de cada trecho enviado pelo agente (cabe folgado no limite de 64 KB do hub).</summary>
    public const int MaximoCaracteresPorTrecho = 8000;

    /// <summary>
    /// Folga além do timeout para o servidor considerar que o agente parou de responder
    /// (o agente encerra o processo no timeout; isto cobre um agente travado ou um aviso perdido).
    /// </summary>
    public static readonly TimeSpan MargemSemResposta = TimeSpan.FromMinutes(2);
}
