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
        public const string AtualizarSessaoRemota = "AtualizarSessaoRemota";
        public const string EnviarSinalSessaoRemota = "EnviarSinalSessaoRemota";
        public const string ResponderProcessos = "ResponderProcessos";
        public const string ResponderServicos = "ResponderServicos";
        public const string ResponderAcaoGerenciamento = "ResponderAcaoGerenciamento";
        public const string ResponderArquivo = "ResponderArquivo";

        /// <summary>Monitoramento contínuo: lote de amostras (<see cref="AmostraMetricasAgente"/>), uma por minuto.</summary>
        public const string EnviarMetricas = "EnviarMetricas";
    }

    /// <summary>
    /// Mensagens do servidor para o agente. Lista fechada: o agente só reage a estes nomes. A única que executa
    /// algo é <see cref="ExecutarComando"/> (terminal remoto), e só se o administrador da máquina liberou
    /// (agent.json "terminalRemoto": true) — ADR-014. <see cref="IniciarSessaoRemota"/> só mostra a tela depois de o
    /// usuário da máquina clicar "Sim", e sempre com a barra visível — ADR-016.
    /// </summary>
    public static class MensagensServidor
    {
        /// <summary>O técnico pediu um inventário novo agora.</summary>
        public const string SolicitarInventario = "SolicitarInventario";

        /// <summary>Terminal remoto: executar um comando avulso (<see cref="ComandoRemotoAgente"/>).</summary>
        public const string ExecutarComando = "ExecutarComando";

        /// <summary>Terminal remoto: encerrar o comando em execução (argumento: ID do comando).</summary>
        public const string CancelarComando = "CancelarComando";

        /// <summary>
        /// Acesso remoto: um técnico pediu para ver a tela (<see cref="SessaoRemotaAgente"/>). Nada é capturado antes de
        /// o usuário da máquina permitir; durante a sessão a barra com o nome do técnico fica na tela (ADR-015, ADR-016).
        /// </summary>
        public const string IniciarSessaoRemota = "IniciarSessaoRemota";

        /// <summary>Acesso remoto: resposta SDP ou candidato ICE vindo do navegador (<see cref="SinalSessaoRemota"/>).</summary>
        public const string SinalSessaoRemota = "SinalSessaoRemota";

        /// <summary>Acesso remoto: o técnico encerrou (argumento: ID da sessão).</summary>
        public const string EncerrarSessaoRemota = "EncerrarSessaoRemota";

        /// <summary>Processos e serviços: listar (<see cref="PedidoListaAgente"/>). Só leitura.</summary>
        public const string ListarProcessos = "ListarProcessos";

        public const string ListarServicos = "ListarServicos";

        /// <summary>
        /// Encerrar um processo ou iniciar/parar/reiniciar um serviço (<see cref="AcaoGerenciamentoAgente"/>). Só se o
        /// administrador da máquina liberou (agent.json "gerenciamentoRemoto": true) — ADR-020.
        /// </summary>
        public const string ExecutarAcaoGerenciamento = "ExecutarAcaoGerenciamento";

        /// <summary>
        /// Transferência de arquivos: uma operação (<see cref="PedidoArquivoAgente"/>: listar pasta, abrir, ler ou gravar
        /// um bloco, concluir, cancelar). Só se o administrador da máquina liberou (agent.json
        /// "transferenciaArquivos": true) — ADR-020.
        /// </summary>
        public const string PedidoArquivo = "PedidoArquivo";
    }

    /// <summary>Máximo de registros de log por chamada aceito pelo hub.</summary>
    public const int MaximoLogsPorEnvio = 50;

    /// <summary>
    /// Mensagem assinada no desafio de autenticação (idêntica a ChavePublicaAgente.MensagemDesafio no backend).
    /// </summary>
    public static byte[] MensagemDesafio(Guid dispositivoId, string desafio) =>
        Encoding.UTF8.GetBytes($"JPHELPDESK-AGENTE-AUTH-v1\n{dispositivoId:D}\n{desafio}");
}
