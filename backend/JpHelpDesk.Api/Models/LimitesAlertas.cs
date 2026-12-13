namespace JpHelpDesk.Api.Models;

/// <summary>Limites dos alertas (Fase 5d — ADR-020).</summary>
public static class LimitesAlertas
{
    /// <summary>De quanto em quanto tempo as regras são avaliadas (o mesmo ritmo das amostras).</summary>
    public static readonly TimeSpan IntervaloAvaliacao = TimeSpan.FromMinutes(1);

    public const int LimitePercentualMinimo = 50;
    public const int LimitePercentualMaximo = 99;

    public const int DuracaoMinimaMinutos = 1;

    /// <summary>Recursos: a janela é lida das amostras, que o agente guarda por até 1 hora quando está sem rede.</summary>
    public const int DuracaoMaximaRecursosMinutos = 60;

    /// <summary>Offline começa em 2 minutos: o sinal de vida do agente chega a cada 30 s.</summary>
    public const int DuracaoMinimaOfflineMinutos = 2;
    public const int DuracaoMaximaOfflineMinutos = 1440;
    public const int DuracaoMaximaServicoMinutos = 60;

    public const int MaximoServicosPorDispositivo = 20;

    /// <summary>Alertas resolvidos mostrados no painel (os abertos aparecem todos).</summary>
    public const int MaximoResolvidosListados = 50;

    /// <summary>Estado gravado quando o serviço monitorado não está mais no computador.</summary>
    public const string ServicoNaoEncontrado = "NAO_ENCONTRADO";

    /// <summary>Estado de serviço considerado normal.</summary>
    public const string ServicoEmExecucao = "EM_EXECUCAO";

    /// <summary>E-mail (inexistente) do usuário de sistema que abre os chamados dos alertas.</summary>
    public const string EmailUsuarioSistema = "monitoramento@sistema.jphelpdesk.local";
    public const string NomeUsuarioSistema = "Monitoramento automático";

    /// <summary>Categoria dos chamados dos alertas: procurada pelo nome e criada na primeira vez (um Id fixo poderia
    /// colidir com uma categoria criada pela tela).</summary>
    public const string NomeCategoriaMonitoramento = "Monitoramento";
    public const string DescricaoCategoriaMonitoramento = "Abertos automaticamente pelos alertas dos computadores";
}
