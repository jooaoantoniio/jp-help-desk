using System.ComponentModel.DataAnnotations;
using JpHelpDesk.Api.DTOs.Common;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Models.Enums;

namespace JpHelpDesk.Api.DTOs.AcessoRemoto;

// ---------- Técnico (hub /hubs/acesso-remoto) ----------

/// <summary>Pedido de acesso remoto a um computador.</summary>
public class IniciarSessaoRemotaRequest
{
    [Required(ErrorMessage = "O dispositivo é obrigatório.")]
    public Guid? DispositivoId { get; set; }

    /// <summary>Por que o acesso é necessário (mostrado ao usuário da máquina no pedido de aceite).</summary>
    [Required(ErrorMessage = "O motivo é obrigatório.")]
    [TamanhoTexto(LimitesSessaoRemota.MaximoCaracteresMotivo, MinimumLength = LimitesSessaoRemota.MinimoCaracteresMotivo,
        ErrorMessage = "O motivo deve ter entre 5 e 500 caracteres.")]
    public string Motivo { get; set; } = string.Empty;

    /// <summary>
    /// Pedir também mouse e teclado. O pedido ao usuário diz "ver e controlar"; sem isso, o agente não aceita entrada
    /// nenhuma (ADR-017).
    /// </summary>
    public bool Controle { get; set; }

    /// <summary>
    /// Sem a pergunta ao usuário (ADR-018). Exige a permissão "Acesso não assistido" e o computador com a trava
    /// local liberada; a barra com o nome do técnico aparece do mesmo jeito.
    /// </summary>
    public bool NaoAssistido { get; set; }

    /// <summary>
    /// Sessão do Windows a acessar (número informado pelo agente em sessoesWindows do dispositivo). Vazio: o agente
    /// escolhe sozinho (a sessão do console, ou a única com usuário).
    /// </summary>
    [Range(1, int.MaxValue, ErrorMessage = "Sessão do Windows inválida.")]
    public int? SessaoWindows { get; set; }
}

/// <summary>Sinalização WebRTC (do navegador para o agente, ou do agente para o navegador).</summary>
public class SinalSessaoRequest
{
    [Required(ErrorMessage = "A sessão é obrigatória.")]
    public Guid? SessaoId { get; set; }

    /// <summary>"offer", "answer" ou "candidate".</summary>
    [Required(ErrorMessage = "O tipo do sinal é obrigatório.")]
    [StringLength(10)]
    public string Tipo { get; set; } = string.Empty;

    [StringLength(LimitesSessaoRemota.MaximoCaracteresSdp, ErrorMessage = "SDP grande demais.")]
    public string? Sdp { get; set; }

    [StringLength(LimitesSessaoRemota.MaximoCaracteresCandidato, ErrorMessage = "Candidato ICE grande demais.")]
    public string? Candidato { get; set; }

    [StringLength(64)]
    public string? SdpMid { get; set; }

    [Range(0, 64)]
    public int? SdpMLineIndex { get; set; }
}

/// <summary>Servidor STUN/TURN para o RTCPeerConnection (credencial temporária no TURN).</summary>
public record ServidorIceResponse(IReadOnlyList<string> Urls, string? Usuario, string? Credencial);

/// <summary>Resposta ao pedido: a sessão criada e os servidores ICE (os mesmos entregues ao agente).</summary>
public record SessaoRemotaIniciadaResponse(SessaoRemotaResponse Sessao, IReadOnlyList<ServidorIceResponse> ServidoresIce);

/// <summary>Sinal entregue ao navegador (mensagem "Sinal" do hub).</summary>
public record SinalParaTecnico(Guid SessaoId, string Tipo, string? Sdp, string? Candidato, string? SdpMid, int? SdpMLineIndex);

/// <summary>Sessão de acesso remoto (histórico e mensagem "SessaoAtualizada" do hub).</summary>
public record SessaoRemotaResponse(
    Guid Id,
    Guid DispositivoId,
    string Hostname,
    ModoSessaoRemota Modo,
    StatusSessaoRemota Status,
    string Motivo,
    bool Controle,
    DateTimeOffset? ControleRetiradoEm,
    string? UsuarioLocal,
    string? Mensagem,
    ReferenciaResponse Usuario,
    ReferenciaResponse? EncerradaPor,
    DateTimeOffset SolicitadaEm,
    DateTimeOffset? AceitaEm,
    DateTimeOffset? IniciadaEm,
    DateTimeOffset? EncerradaEm)
{
    public static SessaoRemotaResponse FromEntity(SessaoRemota s) => new(
        s.Id, s.DispositivoId, s.Dispositivo.Hostname, s.Modo, s.Status, s.Motivo, s.Controle, s.ControleRetiradoEm, s.UsuarioLocal, s.Mensagem,
        new ReferenciaResponse(s.Usuario.Id, s.Usuario.Nome),
        s.EncerradaPor is null ? null : new ReferenciaResponse(s.EncerradaPor.Id, s.EncerradaPor.Nome),
        s.SolicitadaEm, s.AceitaEm, s.IniciadaEm, s.EncerradaEm);
}

// ---------- Agente (hub /hubs/agentes) ----------

/// <summary>Mensagem "IniciarSessaoRemota" (espelha HelpDesk.Agent.Core.Contratos.SessaoRemotaAgente).</summary>
public record SessaoParaAgente(Guid SessaoId, string NomeTecnico, string Motivo, IReadOnlyList<ServidorIceResponse> ServidoresIce, bool Controle,
    bool NaoAssistido, int? SessaoWindows = null);

/// <summary>Mensagem "SinalSessaoRemota" (espelha HelpDesk.Agent.Core.Contratos.SinalSessaoRemota).</summary>
public record SinalParaAgente(Guid SessaoId, string Tipo, string? Sdp, string? Candidato, string? SdpMid, int? SdpMLineIndex);

/// <summary>Mudança de situação informada pelo agente (espelha AtualizacaoSessaoAgente).</summary>
public class AtualizacaoSessaoAgente
{
    [Required]
    public Guid? SessaoId { get; set; }

    /// <summary>AGUARDANDO_ACEITE, CONECTANDO, ATIVA, RECUSADA, ENCERRADA ou FALHOU.</summary>
    [Required(ErrorMessage = "O status é obrigatório.")]
    [StringLength(20)]
    public string Status { get; set; } = string.Empty;

    [StringLength(500)]
    public string? Mensagem { get; set; }

    [StringLength(200)]
    public string? UsuarioLocal { get; set; }

    /// <summary>O usuário clicou "Só ver" na barra: a sessão segue ativa sem mouse e teclado do técnico.</summary>
    public bool ControleRetirado { get; set; }
}

public static class TiposSinal
{
    public const string Oferta = "offer";
    public const string Resposta = "answer";
    public const string Candidato = "candidate";
}
