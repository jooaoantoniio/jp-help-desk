using System.ComponentModel.DataAnnotations;
using JpHelpDesk.Api.Models;

namespace JpHelpDesk.Api.DTOs.Gerenciamento;

// Processos e serviços (Remote Management, Fase 5, parte 5a — ADR-020).
// Espelha HelpDesk.Agent.Core.Contratos.Gerenciamento no agente.

/// <summary>Processo em execução no computador.</summary>
/// <param name="Pid">ID do processo.</param>
/// <param name="Nome">Nome do executável (ex.: notepad.exe).</param>
/// <param name="SessaoId">Sessão do Windows (0 = serviços).</param>
/// <param name="Usuario">Conta dona do processo; null se o Windows não informar.</param>
/// <param name="MemoriaBytes">Memória em uso (working set).</param>
/// <param name="CpuPercentual">Uso de CPU medido em ~1 s (0 a 100, todos os núcleos).</param>
/// <param name="IniciadoEm">Hora de início; null para processos protegidos. Envie de volta ao encerrar.</param>
public record ProcessoDispositivo(
    int Pid,
    string Nome,
    int SessaoId,
    string? Usuario,
    long MemoriaBytes,
    double CpuPercentual,
    DateTimeOffset? IniciadoEm);

/// <summary>Serviço do Windows.</summary>
/// <param name="Nome">Nome interno (ex.: Spooler), usado nas ações.</param>
/// <param name="NomeExibicao">Nome mostrado no Windows (ex.: Spooler de Impressão).</param>
/// <param name="Estado">PARADO, INICIANDO, PARANDO, EM_EXECUCAO, CONTINUANDO, PAUSANDO ou PAUSADO.</param>
/// <param name="Inicializacao">AUTOMATICA, MANUAL, DESABILITADA, BOOT ou SISTEMA.</param>
/// <param name="PodeParar">false = o próprio Windows não deixa parar.</param>
public record ServicoDispositivo(string Nome, string NomeExibicao, string Estado, string Inicializacao, bool PodeParar);

/// <summary>Lista lida agora do computador.</summary>
public record ListaProcessosResponse(DateTimeOffset LidaEm, IReadOnlyList<ProcessoDispositivo> Processos);

public record ListaServicosResponse(DateTimeOffset LidaEm, IReadOnlyList<ServicoDispositivo> Servicos);

/// <summary>Resultado de uma ação.</summary>
/// <param name="Sucesso">false = o computador recusou ou o Windows não fez.</param>
/// <param name="Mensagem">O que aconteceu (ou o motivo da recusa).</param>
/// <param name="EstadoServico">Estado final do serviço (ações de serviço).</param>
public record ResultadoAcaoGerenciamentoResponse(bool Sucesso, string Mensagem, string? EstadoServico);

/// <summary>Encerrar um processo (POST /api/dispositivos/{id}/processos/{pid}/encerramento).</summary>
public class EncerrarProcessoRequest
{
    /// <summary>Nome visto na lista: o agente confere antes de encerrar (o PID pode ter sido reusado).</summary>
    /// <example>notepad.exe</example>
    [Required(ErrorMessage = "O nome do processo é obrigatório.")]
    [StringLength(LimitesGerenciamento.MaximoCaracteresNome, ErrorMessage = "O nome do processo deve ter no máximo 256 caracteres.")]
    public string Nome { get; set; } = string.Empty;

    /// <summary>Hora de início vista na lista (conferida pelo agente quando informada).</summary>
    public DateTimeOffset? IniciadoEm { get; set; }

    /// <example>Programa travado, usuário pediu para fechar.</example>
    [Required(ErrorMessage = "O motivo é obrigatório.")]
    [StringLength(500, MinimumLength = 5, ErrorMessage = "O motivo deve ter entre 5 e 500 caracteres.")]
    public string Motivo { get; set; } = string.Empty;
}

/// <summary>Iniciar, parar ou reiniciar um serviço (POST /api/dispositivos/{id}/servicos/{nome}/acoes).</summary>
public class AcaoServicoRequest
{
    /// <example>REINICIAR</example>
    [Required(ErrorMessage = "A ação é obrigatória.")]
    [RegularExpression("^(INICIAR|PARAR|REINICIAR)$", ErrorMessage = "A ação deve ser INICIAR, PARAR ou REINICIAR.")]
    public string Acao { get; set; } = string.Empty;

    /// <example>Impressões presas na fila.</example>
    [Required(ErrorMessage = "O motivo é obrigatório.")]
    [StringLength(500, MinimumLength = 5, ErrorMessage = "O motivo deve ter entre 5 e 500 caracteres.")]
    public string Motivo { get; set; } = string.Empty;
}

// ---------- Mensagens do agente (hub) ----------

/// <summary>Pedido enviado ao agente (mensagens ListarProcessos e ListarServicos).</summary>
public record PedidoListaParaAgente(Guid PedidoId);

/// <summary>Ação enviada ao agente (mensagem ExecutarAcaoGerenciamento).</summary>
public record AcaoGerenciamentoParaAgente(
    Guid PedidoId, string Acao, string? Servico, int? Pid, string? NomeProcesso, DateTimeOffset? IniciadoEm);

/// <summary>Resposta do agente com os processos.</summary>
public class ListaProcessosAgente : IValidatableObject
{
    public Guid PedidoId { get; set; }

    public List<ProcessoDispositivo> Processos { get; set; } = [];

    [StringLength(1000)]
    public string? Erro { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Processos.Count > LimitesGerenciamento.MaximoProcessos)
        {
            yield return new ValidationResult($"No máximo {LimitesGerenciamento.MaximoProcessos} processos.");
        }

        if (Processos.Any(p => p.Pid < 0 || Grande(p.Nome) || Grande(p.Usuario) || p.MemoriaBytes < 0
            || p.CpuPercentual is < 0 or > 100 || double.IsNaN(p.CpuPercentual)))
        {
            yield return new ValidationResult("Processo com dados inválidos.");
        }
    }

    internal static bool Grande(string? texto) => texto is not null && texto.Length > LimitesGerenciamento.MaximoCaracteresNome;
}

/// <summary>Resposta do agente com os serviços.</summary>
public class ListaServicosAgente : IValidatableObject
{
    private static readonly HashSet<string> Estados = ["PARADO", "INICIANDO", "PARANDO", "EM_EXECUCAO", "CONTINUANDO", "PAUSANDO", "PAUSADO"];
    private static readonly HashSet<string> Inicializacoes = ["AUTOMATICA", "MANUAL", "DESABILITADA", "BOOT", "SISTEMA"];

    public Guid PedidoId { get; set; }

    public List<ServicoDispositivo> Servicos { get; set; } = [];

    [StringLength(1000)]
    public string? Erro { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Servicos.Count > LimitesGerenciamento.MaximoServicos)
        {
            yield return new ValidationResult($"No máximo {LimitesGerenciamento.MaximoServicos} serviços.");
        }

        if (Servicos.Any(s => string.IsNullOrEmpty(s.Nome) || ListaProcessosAgente.Grande(s.Nome) || ListaProcessosAgente.Grande(s.NomeExibicao)
            || !Estados.Contains(s.Estado) || !Inicializacoes.Contains(s.Inicializacao)))
        {
            yield return new ValidationResult("Serviço com dados inválidos.");
        }
    }

    internal static bool EstadoValido(string? estado) => estado is null || Estados.Contains(estado);
}

/// <summary>Resultado de uma ação, enviado pelo agente.</summary>
public class ResultadoAcaoAgente : IValidatableObject
{
    public Guid PedidoId { get; set; }

    public bool Sucesso { get; set; }

    [Required]
    [StringLength(2000)]
    public string Mensagem { get; set; } = string.Empty;

    public string? EstadoServico { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!ListaServicosAgente.EstadoValido(EstadoServico))
        {
            yield return new ValidationResult("Estado de serviço inválido.");
        }
    }
}
