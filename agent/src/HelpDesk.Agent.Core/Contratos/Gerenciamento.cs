namespace HelpDesk.Agent.Core.Contratos;

// Processos e serviços (Fase 5, parte 5a — ADR-020). Espelha DTOs/Gerenciamento no backend.
// O servidor manda um pedido com um ID; o agente responde chamando um método do hub com o mesmo ID. Assim o trabalho
// (que pode levar até um minuto ao reiniciar um serviço) não prende o recebimento de mensagens do SignalR.

/// <summary>Pedido de lista (mensagens <c>ListarProcessos</c> e <c>ListarServicos</c>).</summary>
public record PedidoListaAgente(Guid PedidoId);

/// <summary>Processo em execução.</summary>
/// <param name="SessaoId">Sessão do Windows (0 = serviços).</param>
/// <param name="Usuario">Conta dona do processo (DOMINIO\usuario); null se o Windows não informar.</param>
/// <param name="CpuPercentual">Uso de CPU medido em ~1 s, de 0 a 100 (soma de todos os núcleos).</param>
/// <param name="IniciadoEm">Hora de início; null para processos que o serviço não pode abrir.</param>
public record ProcessoAgente(
    int Pid,
    string Nome,
    int SessaoId,
    string? Usuario,
    long MemoriaBytes,
    double CpuPercentual,
    DateTimeOffset? IniciadoEm);

/// <summary>Serviço do Windows.</summary>
/// <param name="Estado">Um de <see cref="EstadosServico"/>.</param>
/// <param name="Inicializacao">Um de <see cref="InicializacoesServico"/>.</param>
public record ServicoAgente(string Nome, string NomeExibicao, string Estado, string Inicializacao, bool PodeParar);

/// <summary>Resposta de lista. <paramref name="Erro"/> preenchido = a lista não pôde ser lida.</summary>
public record ListaProcessosAgente(Guid PedidoId, IReadOnlyList<ProcessoAgente> Processos, string? Erro);

public record ListaServicosAgente(Guid PedidoId, IReadOnlyList<ServicoAgente> Servicos, string? Erro);

/// <summary>Mensagem <c>ExecutarAcaoGerenciamento</c>.</summary>
/// <param name="Acao">Um de <see cref="AcoesGerenciamento"/>.</param>
/// <param name="Servico">Nome do serviço (ações de serviço).</param>
/// <param name="Pid">PID (encerrar processo).</param>
/// <param name="NomeProcesso">Nome visto pelo técnico: o agente confere antes de encerrar (o PID pode ter sido reusado).</param>
/// <param name="IniciadoEm">Hora de início vista pelo técnico, conferida quando disponível.</param>
public record AcaoGerenciamentoAgente(
    Guid PedidoId,
    string Acao,
    string? Servico,
    int? Pid,
    string? NomeProcesso,
    DateTimeOffset? IniciadoEm);

/// <param name="Sucesso">A ação foi feita.</param>
/// <param name="Mensagem">O que aconteceu, em português, para o técnico.</param>
/// <param name="EstadoServico">Estado final do serviço (ações de serviço).</param>
public record ResultadoAcaoAgente(Guid PedidoId, bool Sucesso, string Mensagem, string? EstadoServico);

public static class AcoesGerenciamento
{
    public const string EncerrarProcesso = "ENCERRAR_PROCESSO";
    public const string IniciarServico = "INICIAR_SERVICO";
    public const string PararServico = "PARAR_SERVICO";
    public const string ReiniciarServico = "REINICIAR_SERVICO";

    public static readonly IReadOnlySet<string> Todas =
        new HashSet<string>([EncerrarProcesso, IniciarServico, PararServico, ReiniciarServico]);
}

public static class EstadosServico
{
    public const string Parado = "PARADO";
    public const string Iniciando = "INICIANDO";
    public const string Parando = "PARANDO";
    public const string EmExecucao = "EM_EXECUCAO";
    public const string Continuando = "CONTINUANDO";
    public const string Pausando = "PAUSANDO";
    public const string Pausado = "PAUSADO";
}

public static class InicializacoesServico
{
    public const string Automatica = "AUTOMATICA";
    public const string Manual = "MANUAL";
    public const string Desabilitada = "DESABILITADA";
    public const string Boot = "BOOT";
    public const string Sistema = "SISTEMA";
}

/// <summary>Limites (os mesmos do backend: JpHelpDesk.Api.Models.LimitesGerenciamento).</summary>
public static class LimitesGerenciamento
{
    public const int MaximoProcessos = 2000;
    public const int MaximoServicos = 1000;
    public const int MaximoCaracteresNome = 256;

    /// <summary>Espera por cada mudança de estado de um serviço (parar, iniciar).</summary>
    public const int EsperaServicoSegundos = 30;
}
