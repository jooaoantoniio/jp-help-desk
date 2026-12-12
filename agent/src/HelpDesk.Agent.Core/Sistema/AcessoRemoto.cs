using HelpDesk.Agent.Core.Contratos;

namespace HelpDesk.Agent.Core.Sistema;

/// <summary>Chamadas do acesso remoto ao servidor (no runtime, métodos do hub; nos testes, um canal falso).</summary>
public interface ICanalSessoes
{
    Task AtualizarAsync(AtualizacaoSessaoAgente atualizacao, CancellationToken ct);

    Task EnviarSinalAsync(SinalSessaoRemota sinal, CancellationToken ct);
}

/// <summary>
/// Acesso remoto no agente (Fase 4 — ADR-015/ADR-016; implementação Windows em HelpDesk.Agent.RemoteAccess).
/// Uma sessão por vez. Toda sessão passa por: aceite do usuário → barra visível → vídeo. Se o canal com o servidor
/// cair, a sessão termina.
/// </summary>
public interface IAcessoRemoto
{
    /// <summary>Recebe o pedido e volta na hora (aceite, helper e WebRTC seguem em segundo plano).</summary>
    /// <param name="conexao">Vida do canal WSS: cancelado quando ele cai, encerra a sessão.</param>
    void Receber(SessaoRemotaAgente sessao, ICanalSessoes canal, CancellationToken conexao);

    /// <summary>Resposta SDP ou candidato ICE do navegador (ignora sessões que não estão abertas).</summary>
    void ReceberSinal(SinalSessaoRemota sinal);

    /// <summary>O técnico encerrou.</summary>
    void Encerrar(Guid sessaoId);

    /// <summary>Espera a sessão em andamento terminar (queda do canal, parada do serviço, testes).</summary>
    Task AguardarAsync();

    /// <summary>Sessões do Windows que o técnico pode escolher (ADR-018, 4c). Informadas ao servidor com a identificação.</summary>
    IReadOnlyList<SessaoWindowsAgente> Sessoes() => [];
}
