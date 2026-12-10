namespace JpHelpDesk.Api.Models.Enums;

/// <summary>Interpretador usado pelo terminal remoto (Fase 3).</summary>
public enum ShellComando
{
    /// <summary>Windows PowerShell 5.1 (<c>powershell.exe -Command</c>), presente em todas as versões suportadas.</summary>
    Powershell,

    /// <summary>Prompt de comando (<c>cmd.exe /c</c>).</summary>
    Cmd
}

/// <summary>Situação de um comando remoto.</summary>
public enum StatusComando
{
    /// <summary>Enviado ao agente; ainda não começou.</summary>
    Pendente,

    /// <summary>O agente iniciou o processo.</summary>
    Executando,

    /// <summary>O processo terminou sozinho (o resultado está no código de saída).</summary>
    Concluido,

    /// <summary>O agente não conseguiu iniciar o processo.</summary>
    Falhou,

    /// <summary>Passou do tempo limite e foi encerrado pelo agente.</summary>
    TempoEsgotado,

    /// <summary>Cancelado pelo técnico.</summary>
    Cancelado,

    /// <summary>O agente recusou (terminal remoto não habilitado na máquina, ou dados fora dos limites).</summary>
    Recusado,

    /// <summary>A conexão com o agente caiu ou ele parou de responder; o agente encerra o processo ao perder o canal.</summary>
    Interrompido
}

/// <summary>De qual saída do processo veio o texto.</summary>
public enum FluxoSaida
{
    /// <summary>Saída padrão (stdout).</summary>
    Saida,

    /// <summary>Saída de erro (stderr).</summary>
    Erro
}

public static class StatusComandoExtensions
{
    /// <summary>Pendente ou executando: ocupa o "um comando por vez" do dispositivo.</summary>
    public static bool EmAndamento(this StatusComando status) =>
        status is StatusComando.Pendente or StatusComando.Executando;
}
