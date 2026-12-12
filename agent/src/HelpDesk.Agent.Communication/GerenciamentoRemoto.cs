using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Sistema;
using Microsoft.Extensions.Logging;

namespace HelpDesk.Agent.Communication;

/// <summary>Respostas ao servidor (no runtime, métodos do hub; nos testes, um canal falso).</summary>
public interface ICanalGerenciamento
{
    Task ResponderProcessosAsync(ListaProcessosAgente lista, CancellationToken ct);

    Task ResponderServicosAsync(ListaServicosAgente lista, CancellationToken ct);

    Task ResponderAcaoAsync(ResultadoAcaoAgente resultado, CancellationToken ct);
}

/// <summary>
/// Processos e serviços no agente (Fase 5, parte 5a — ADR-020). Cada pedido do servidor volta na hora (o trabalho
/// segue em segundo plano) e a resposta vai por um método do hub com o mesmo ID.
/// <list type="bullet">
/// <item>Listas: só leitura, sem trava; no máximo duas ao mesmo tempo.</item>
/// <item>Ações: só com a trava local liberada (agent.json "gerenciamentoRemoto", que o servidor não altera); uma por
/// vez; cada uma registrada no log local (e no Visualizador de Eventos, como serviço).</item>
/// </list>
/// </summary>
public sealed class GerenciamentoRemoto(
    IGerenciadorSistema sistema,
    TravaGerenciamentoRemoto trava,
    ILogger<GerenciamentoRemoto> logger)
{
    private readonly SemaphoreSlim _listas = new(2, 2);
    private readonly SemaphoreSlim _acoes = new(1, 1);

    public bool Liberado() => trava.Liberado();

    public void ReceberListaProcessos(PedidoListaAgente pedido, ICanalGerenciamento canal, CancellationToken conexao) =>
        _ = Task.Run(() => ListarProcessosAsync(pedido.PedidoId, canal, conexao), CancellationToken.None);

    public void ReceberListaServicos(PedidoListaAgente pedido, ICanalGerenciamento canal, CancellationToken conexao) =>
        _ = Task.Run(() => ListarServicosAsync(pedido.PedidoId, canal, conexao), CancellationToken.None);

    public void ReceberAcao(AcaoGerenciamentoAgente acao, ICanalGerenciamento canal, CancellationToken conexao) =>
        _ = Task.Run(() => ExecutarAcaoAsync(acao, canal, conexao), CancellationToken.None);

    private async Task ListarProcessosAsync(Guid pedidoId, ICanalGerenciamento canal, CancellationToken conexao)
    {
        ListaProcessosAgente resposta;
        if (!_listas.Wait(0))
        {
            resposta = new(pedidoId, [], "Outras listas estão sendo lidas neste computador. Tente de novo em instantes.");
        }
        else
        {
            try
            {
                resposta = new(pedidoId, sistema.ListarProcessos(conexao), null);
            }
            catch (OperationCanceledException)
            {
                return; // o canal caiu durante a medição: ninguém espera a resposta
            }
            catch (Exception e)
            {
                logger.LogWarning("Não foi possível listar os processos: {Erro}", e.Message);
                resposta = new(pedidoId, [], "Não foi possível listar os processos: " + e.Message);
            }
            finally
            {
                _listas.Release();
            }
        }

        await ResponderAsync(() => canal.ResponderProcessosAsync(resposta, conexao), conexao);
    }

    private async Task ListarServicosAsync(Guid pedidoId, ICanalGerenciamento canal, CancellationToken conexao)
    {
        ListaServicosAgente resposta;
        if (!_listas.Wait(0))
        {
            resposta = new(pedidoId, [], "Outras listas estão sendo lidas neste computador. Tente de novo em instantes.");
        }
        else
        {
            try
            {
                resposta = new(pedidoId, sistema.ListarServicos(), null);
            }
            catch (Exception e)
            {
                logger.LogWarning("Não foi possível listar os serviços: {Erro}", e.Message);
                resposta = new(pedidoId, [], "Não foi possível listar os serviços: " + e.Message);
            }
            finally
            {
                _listas.Release();
            }
        }

        await ResponderAsync(() => canal.ResponderServicosAsync(resposta, conexao), conexao);
    }

    private async Task ExecutarAcaoAsync(AcaoGerenciamentoAgente acao, ICanalGerenciamento canal, CancellationToken conexao)
    {
        var resultado = Executar(acao);
        await ResponderAsync(() => canal.ResponderAcaoAsync(
            new ResultadoAcaoAgente(acao.PedidoId, resultado.Sucesso, resultado.Mensagem, resultado.EstadoServico), conexao), conexao);
    }

    private ResultadoGerenciamento Executar(AcaoGerenciamentoAgente acao)
    {
        if (!trava.Liberado())
        {
            logger.LogWarning("Ação {Acao} recusada: o gerenciamento remoto não está liberado neste computador.", acao.Acao);
            return new(false, "O gerenciamento de processos e serviços não está liberado neste computador (agent.json: gerenciamentoRemoto).");
        }

        if (Validar(acao) is { } invalido)
        {
            logger.LogWarning("Ação {Acao} recusada: {Motivo}", acao.Acao, invalido);
            return new(false, invalido);
        }

        if (!_acoes.Wait(0))
        {
            return new(false, "Outra ação em processo ou serviço está em andamento neste computador. Aguarde.");
        }

        try
        {
            var alvo = acao.Acao == AcoesGerenciamento.EncerrarProcesso ? $"processo {acao.NomeProcesso} ({acao.Pid})" : $"serviço {acao.Servico}";
            logger.LogInformation("Gerenciamento remoto: {Acao} em {Alvo} (pedido {PedidoId}).", acao.Acao, alvo, acao.PedidoId);

            var resultado = acao.Acao == AcoesGerenciamento.EncerrarProcesso
                ? sistema.EncerrarProcesso(acao.Pid!.Value, acao.NomeProcesso!, acao.IniciadoEm)
                : sistema.AlterarServico(acao.Servico!, acao.Acao);

            if (resultado.Sucesso)
            {
                logger.LogInformation("Gerenciamento remoto: {Mensagem}", resultado.Mensagem);
            }
            else
            {
                logger.LogWarning("Gerenciamento remoto: {Acao} em {Alvo} não foi feita: {Mensagem}", acao.Acao, alvo, resultado.Mensagem);
            }

            return resultado;
        }
        catch (Exception e)
        {
            logger.LogError("Gerenciamento remoto: falha inesperada em {Acao}: {Erro}", acao.Acao, e.Message);
            return new(false, "Falha inesperada no agente: " + e.Message);
        }
        finally
        {
            _acoes.Release();
        }
    }

    /// <summary>O servidor já confere; aqui é defesa em profundidade (o agente não confia no pedido).</summary>
    internal static string? Validar(AcaoGerenciamentoAgente acao)
    {
        if (!AcoesGerenciamento.Todas.Contains(acao.Acao))
        {
            return $"Ação desconhecida: {acao.Acao}.";
        }

        if (acao.Acao == AcoesGerenciamento.EncerrarProcesso)
        {
            return acao.Pid is > 0 && NomeValido(acao.NomeProcesso) ? null : "Pedido de encerrar processo sem PID ou nome válido.";
        }

        return NomeValido(acao.Servico) ? null : "Pedido de serviço sem um nome válido.";
    }

    private static bool NomeValido(string? nome) =>
        !string.IsNullOrWhiteSpace(nome)
        && nome.Length <= LimitesGerenciamento.MaximoCaracteresNome
        && !nome.Any(char.IsControl)
        && nome.IndexOfAny(['\\', '/']) < 0;

    private async Task ResponderAsync(Func<Task> enviar, CancellationToken conexao)
    {
        try
        {
            await enviar();
        }
        catch (Exception e) when (e is not OperationCanceledException || conexao.IsCancellationRequested)
        {
            // Canal caiu: o servidor desiste do pedido sozinho (tempo-limite).
            logger.LogWarning("Não foi possível responder ao servidor: {Erro}", e.Message);
        }
    }
}
