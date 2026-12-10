using System.Text;

namespace HelpDesk.Agent.Core.Contratos;

/// <summary>
/// Contrato com o backend (JpHelpDesk.Api). Qualquer mudança aqui precisa ser espelhada lá —
/// o teste de ponta a ponta do backend (AgenteRealTests) roda este cliente contra a API real.
/// </summary>
public static class ProtocoloAgente
{
    public const string RotaRegistro = "api/agentes/registro";
    public const string RotaDesafio = "api/agentes/desafio";
    public const string RotaAutenticar = "api/agentes/autenticar";
    public const string RotaHub = "hubs/agentes";
    public const string RotaInventario = "api/agentes/inventario";

    /// <summary>Métodos do hub chamados pelo agente.</summary>
    public static class MetodosHub
    {
        public const string Heartbeat = "Heartbeat";
        public const string AtualizarIdentificacao = "AtualizarIdentificacao";
        public const string EnviarLogs = "EnviarLogs";
        public const string IniciarComando = "IniciarComando";
        public const string EnviarSaidaComando = "EnviarSaidaComando";
        public const string FinalizarComando = "FinalizarComando";
    }

    /// <summary>
    /// Mensagens do servidor para o agente. Lista fechada: o agente só reage a estes nomes. A única que executa
    /// algo é <see cref="ExecutarComando"/> (terminal remoto), e só se o administrador da máquina liberou
    /// (agent.json "terminalRemoto": true) — ADR-014.
    /// </summary>
    public static class MensagensServidor
    {
        /// <summary>O técnico pediu um inventário novo agora.</summary>
        public const string SolicitarInventario = "SolicitarInventario";

        /// <summary>Terminal remoto: executar um comando avulso (<see cref="ComandoRemotoAgente"/>).</summary>
        public const string ExecutarComando = "ExecutarComando";

        /// <summary>Terminal remoto: encerrar o comando em execução (argumento: ID do comando).</summary>
        public const string CancelarComando = "CancelarComando";
    }

    /// <summary>Máximo de registros de log por chamada aceito pelo hub.</summary>
    public const int MaximoLogsPorEnvio = 50;

    /// <summary>
    /// Mensagem assinada no desafio de autenticação (idêntica a ChavePublicaAgente.MensagemDesafio no backend).
    /// </summary>
    public static byte[] MensagemDesafio(Guid dispositivoId, string desafio) =>
        Encoding.UTF8.GetBytes($"JPHELPDESK-AGENTE-AUTH-v1\n{dispositivoId:D}\n{desafio}");
}
