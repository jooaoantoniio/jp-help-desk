using JpHelpDesk.Api.Models.Enums;

namespace JpHelpDesk.Api.Models;

/// <summary>
/// Sessão de acesso remoto (Remote Management, Fase 4 — ADR-015/ADR-016): quem pediu, em qual computador, por quê,
/// quem estava na tela e respondeu, quando começou, quando e como terminou. O vídeo não passa pelo servidor
/// (vai direto do agente para o navegador por WebRTC); aqui fica só a sinalização e o registro.
/// </summary>
public class SessaoRemota
{
    public Guid Id { get; set; }

    public Guid DispositivoId { get; set; }
    public Dispositivo Dispositivo { get; set; } = null!;

    /// <summary>Técnico que pediu o acesso.</summary>
    public int UsuarioId { get; set; }
    public Usuario Usuario { get; set; } = null!;

    public ModoSessaoRemota Modo { get; set; }

    public StatusSessaoRemota Status { get; set; }

    /// <summary>Justificativa obrigatória (aparece para o usuário da máquina no pedido de aceite).</summary>
    public string Motivo { get; set; } = string.Empty;

    /// <summary>Usuário do Windows que estava na tela e respondeu ao pedido (DOMINIO\nome).</summary>
    public string? UsuarioLocal { get; set; }

    /// <summary>Explicação do agente ou do servidor para recusa, falha ou encerramento.</summary>
    public string? Mensagem { get; set; }

    /// <summary>Conexão do hub dos agentes que recebeu o pedido: se cair, a sessão é interrompida.</summary>
    public string? ConexaoAgenteId { get; set; }

    /// <summary>Conexão do hub de acesso remoto do técnico: só ela troca sinais e recebe atualizações desta sessão.</summary>
    public string? ConexaoTecnicoId { get; set; }

    public DateTimeOffset SolicitadaEm { get; set; }

    /// <summary>O técnico pediu "ver e controlar" (e o usuário aceitou esse pedido, se a sessão foi aceita).</summary>
    public bool Controle { get; set; }

    /// <summary>O usuário clicou "Só ver" na barra: a partir daí, só visualização.</summary>
    public DateTimeOffset? ControleRetiradoEm { get; set; }

    /// <summary>O usuário da máquina clicou "Sim".</summary>
    public DateTimeOffset? AceitaEm { get; set; }

    /// <summary>Vídeo conectado.</summary>
    public DateTimeOffset? IniciadaEm { get; set; }

    public DateTimeOffset? EncerradaEm { get; set; }

    /// <summary>Técnico que encerrou (quando foi ele).</summary>
    public int? EncerradaPorId { get; set; }
    public Usuario? EncerradaPor { get; set; }

    public string? Ip { get; set; }
}

/// <summary>Limites do acesso remoto (iguais no agente: HelpDesk.Agent.Core.Contratos.LimitesSessaoRemota).</summary>
public static class LimitesSessaoRemota
{
    public const int MinimoCaracteresMotivo = 5;
    public const int MaximoCaracteresMotivo = 500;
    public const int MaximoCaracteresSdp = 32 * 1024;
    public const int MaximoCaracteresCandidato = 1024;

    /// <summary>Sessões do Windows aceitas na identificação do agente (Parte 4c).</summary>
    public const int MaximoSessoesWindows = 64;

    /// <summary>Tempo que o usuário tem para responder ao pedido (o agente nega sozinho depois disso).</summary>
    public const int SegundosAceite = 60;

    /// <summary>
    /// Sessão ainda pendente (sem resposta do agente) depois deste tempo é dada como perdida — cobre um agente que
    /// travou ou um aviso que não chegou, para o computador não ficar bloqueado para novos pedidos.
    /// </summary>
    public static readonly TimeSpan LimitePendente = TimeSpan.FromSeconds(SegundosAceite + 60);
}

/// <summary>Um pedido de acesso remoto já feito (para o limite de pedidos, ADR-021): em qual computador e quando.</summary>
public record PedidoAcessoRemoto(Guid DispositivoId, DateTimeOffset SolicitadaEm);
