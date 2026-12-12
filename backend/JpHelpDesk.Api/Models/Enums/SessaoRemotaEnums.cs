namespace JpHelpDesk.Api.Models.Enums;

/// <summary>Como o acesso foi autorizado.</summary>
public enum ModoSessaoRemota
{
    /// <summary>O usuário da máquina permitiu na hora (pergunta "Permitir/Negar").</summary>
    Assistido,

    /// <summary>
    /// Sem pergunta (ADR-018): exige a permissão "Acesso não assistido" do técnico e a trava liberada na máquina.
    /// A barra com o nome do técnico aparece do mesmo jeito.
    /// </summary>
    NaoAssistido
}

/// <summary>Situação de uma sessão de acesso remoto.</summary>
public enum StatusSessaoRemota
{
    /// <summary>Pedido enviado ao agente.</summary>
    Solicitada,

    /// <summary>A pergunta "Permitir/Negar" está na tela do usuário.</summary>
    AguardandoAceite,

    /// <summary>O usuário permitiu; a conexão de vídeo está sendo aberta.</summary>
    Conectando,

    /// <summary>Vídeo conectado; a barra com o nome do técnico está na tela do usuário.</summary>
    Ativa,

    /// <summary>Negado pelo usuário, sem resposta, sem usuário na tela ou computador ocupado.</summary>
    Recusada,

    /// <summary>Encerrada pelo técnico, pelo usuário (barra) ou pelo navegador.</summary>
    Encerrada,

    /// <summary>Falha técnica no agente (captura, codificador, conexão de vídeo).</summary>
    Falhou,

    /// <summary>A conexão do agente ou do técnico com o servidor caiu, ou o agente parou de responder.</summary>
    Interrompida
}

public static class StatusSessaoRemotaExtensions
{
    /// <summary>Ocupa o computador ("uma sessão por vez").</summary>
    public static bool EmAndamento(this StatusSessaoRemota status) =>
        status is StatusSessaoRemota.Solicitada or StatusSessaoRemota.AguardandoAceite
            or StatusSessaoRemota.Conectando or StatusSessaoRemota.Ativa;
}
