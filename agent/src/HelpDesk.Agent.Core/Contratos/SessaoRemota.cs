namespace HelpDesk.Agent.Core.Contratos;

// Acesso remoto (Fase 4 — ADR-015/ADR-016). Espelhos dos DTOs do backend (DTOs/Agentes/SessaoRemotaAgenteDtos.cs).

/// <summary>Servidor STUN/TURN para o WebRTC. O TURN vem com credencial temporária emitida pela API.</summary>
public record ServidorIce(IReadOnlyList<string> Urls, string? Usuario, string? Credencial);

/// <summary>
/// Mensagem "IniciarSessaoRemota": um técnico pediu para ver a tela. O agente pergunta ao usuário da máquina
/// antes de qualquer captura.
/// </summary>
/// <param name="Controle">
/// O técnico pediu também mouse e teclado. A pergunta ao usuário diz isso; sem esse pedido, o agente não aceita
/// entrada nenhuma na sessão (ADR-017).
/// </param>
/// <param name="NaoAssistido">
/// Sem a pergunta ao usuário (ADR-018). O servidor só manda isso para técnico com a permissão "Acesso não assistido";
/// o agente confere de novo a própria trava local e recusa se ela não estiver liberada. A barra aparece do mesmo jeito.
/// </param>
/// <param name="SessaoWindows">
/// Sessão do Windows escolhida pelo técnico (ADR-018, 4c); <c>null</c> = a que está na tela física ou, se só houver uma
/// sessão com usuário, essa.
/// </param>
public record SessaoRemotaAgente(Guid SessaoId, string NomeTecnico, string Motivo, IReadOnlyList<ServidorIce> ServidoresIce,
    bool Controle = false, bool NaoAssistido = false, int? SessaoWindows = null);

/// <summary>Sessão do Windows (console ou RDP) informada ao servidor para o técnico escolher (ADR-018, 4c).</summary>
/// <param name="Id">ID da sessão no Windows.</param>
/// <param name="Usuario">DOMINIO\nome; <c>null</c> na tela de login.</param>
/// <param name="Tipo">Um de <see cref="TiposSessaoWindows"/>.</param>
/// <param name="Estado">Um de <see cref="EstadosSessaoWindows"/>.</param>
public record SessaoWindowsAgente(int Id, string? Usuario, string Tipo, string Estado);

public static class TiposSessaoWindows
{
    /// <summary>A tela física do computador.</summary>
    public const string Console = "CONSOLE";
    /// <summary>Área de Trabalho Remota.</summary>
    public const string Rdp = "RDP";
}

public static class EstadosSessaoWindows
{
    /// <summary>Com tela (alguém pode estar usando).</summary>
    public const string Ativa = "ATIVA";
    /// <summary>Usuário desconectado: a sessão existe, mas não há tela para transmitir nem quem responda.</summary>
    public const string Desconectada = "DESCONECTADA";
}

/// <summary>
/// Sinalização WebRTC repassada pelo servidor entre o agente e o navegador do técnico.
/// </summary>
/// <param name="Tipo">Um de <see cref="TiposSinal"/>.</param>
/// <param name="Sdp">Oferta ou resposta (SDP).</param>
/// <param name="Candidato">Linha "candidate:..." do ICE (vazia = fim dos candidatos).</param>
public record SinalSessaoRemota(Guid SessaoId, string Tipo, string? Sdp, string? Candidato, string? SdpMid, int? SdpMLineIndex);

/// <summary>Mudança de situação da sessão informada pelo agente.</summary>
/// <param name="Status">Um de <see cref="StatusSessaoAgente"/>.</param>
/// <param name="UsuarioLocal">Usuário do Windows que viu o pedido (DOMINIO\nome), quando houver.</param>
/// <param name="ControleRetirado">
/// <c>true</c> quando o usuário clicou "Só ver" na barra: a sessão continua ativa, sem mouse e teclado do técnico.
/// </param>
public record AtualizacaoSessaoAgente(Guid SessaoId, string Status, string? Mensagem, string? UsuarioLocal, bool ControleRetirado = false);

public static class TiposSinal
{
    public const string Oferta = "offer";
    public const string Resposta = "answer";
    public const string Candidato = "candidate";
}

public static class StatusSessaoAgente
{
    /// <summary>A pergunta "Permitir/Negar" está na tela do usuário.</summary>
    public const string AguardandoAceite = "AGUARDANDO_ACEITE";

    /// <summary>O usuário permitiu; o helper e a conexão WebRTC estão sendo abertos.</summary>
    public const string Conectando = "CONECTANDO";

    /// <summary>Vídeo passando: a conexão WebRTC ficou "connected" (a barra já está na tela do usuário).</summary>
    public const string Ativa = "ATIVA";

    /// <summary>Negado pelo usuário, sem resposta em 60 s, sem usuário na tela ou outra sessão em andamento.</summary>
    public const string Recusada = "RECUSADA";

    /// <summary>Encerrada normalmente (técnico, usuário pela barra, ou conexão fechada).</summary>
    public const string Encerrada = "ENCERRADA";

    /// <summary>Falha técnica (helper, captura, codificador, WebRTC).</summary>
    public const string Falhou = "FALHOU";
}

/// <summary>Limites do acesso remoto (os mesmos do backend: JpHelpDesk.Api.Models.LimitesSessaoRemota).</summary>
public static class LimitesSessaoRemota
{
    /// <summary>Tempo para o usuário responder ao pedido; sem resposta, é negado.</summary>
    public const int SegundosAceite = 60;

    /// <summary>Máximo de sessões do Windows informadas por computador.</summary>
    public const int MaximoSessoesWindows = 64;

    public const int MaximoCaracteresMotivo = 500;
    public const int MaximoCaracteresNomeTecnico = 100;

    /// <summary>Tamanho máximo de um SDP (oferta/resposta), bem abaixo do limite de 64 KB do hub.</summary>
    public const int MaximoCaracteresSdp = 32 * 1024;

    public const int MaximoCaracteresCandidato = 1024;
}
