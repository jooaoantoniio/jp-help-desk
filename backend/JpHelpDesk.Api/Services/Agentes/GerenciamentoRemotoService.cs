using JpHelpDesk.Api.DTOs.Gerenciamento;
using JpHelpDesk.Api.Exceptions;
using JpHelpDesk.Api.Hubs;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Repositories;
using Microsoft.AspNetCore.SignalR;

namespace JpHelpDesk.Api.Services.Agentes;

public interface IGerenciamentoRemotoService
{
    // ---------- Equipe (HelpDesk Web) ----------

    /// <summary>Processos lidos agora do computador (só leitura).</summary>
    Task<ListaProcessosResponse> ListarProcessosAsync(Guid dispositivoId, CancellationToken cancellationToken);

    /// <summary>Serviços lidos agora do computador (só leitura).</summary>
    Task<ListaServicosResponse> ListarServicosAsync(Guid dispositivoId, CancellationToken cancellationToken);

    /// <summary>Encerra um processo e espera o resultado (permissão + trava local; auditado).</summary>
    Task<ResultadoAcaoGerenciamentoResponse> EncerrarProcessoAsync(
        Guid dispositivoId, int pid, EncerrarProcessoRequest request, string? ip, CancellationToken cancellationToken);

    /// <summary>Inicia, para ou reinicia um serviço e espera o resultado (permissão + trava local; auditado).</summary>
    Task<ResultadoAcaoGerenciamentoResponse> AlterarServicoAsync(
        Guid dispositivoId, string servico, AcaoServicoRequest request, string? ip, CancellationToken cancellationToken);

    // ---------- Agente (hub) ----------

    void ReceberProcessos(Guid dispositivoId, ListaProcessosAgente lista);

    void ReceberServicos(Guid dispositivoId, ListaServicosAgente lista);

    void ReceberResultado(Guid dispositivoId, ResultadoAcaoAgente resultado);
}

/// <summary>Processos e serviços (Remote Management, Fase 5, parte 5a — ADR-020).</summary>
public class GerenciamentoRemotoService(
    IDispositivoRepository dispositivos,
    IPermissaoGerenciamentoService permissoes,
    IAuditoriaService auditoria,
    ConexoesAgentes conexoes,
    PedidosAgente pedidos,
    IHubContext<AgentesHub> hub,
    TimeProvider timeProvider,
    ILogger<GerenciamentoRemotoService> logger) : IGerenciamentoRemotoService
{
    /// <summary>Nomes das mensagens no agente (HelpDesk.Agent.Core.Contratos.ProtocoloAgente.MensagensServidor).</summary>
    public const string MensagemListarProcessos = "ListarProcessos";
    public const string MensagemListarServicos = "ListarServicos";
    public const string MensagemExecutarAcao = "ExecutarAcaoGerenciamento";

    private static readonly Dictionary<string, (string AcaoAgente, string Verbo, string Auditoria)> AcoesServico = new()
    {
        ["INICIAR"] = ("INICIAR_SERVICO", "Iniciar", AcoesAuditoria.ServicoIniciado),
        ["PARAR"] = ("PARAR_SERVICO", "Parar", AcoesAuditoria.ServicoParado),
        ["REINICIAR"] = ("REINICIAR_SERVICO", "Reiniciar", AcoesAuditoria.ServicoReiniciado)
    };

    public async Task<ListaProcessosResponse> ListarProcessosAsync(Guid dispositivoId, CancellationToken cancellationToken)
    {
        var conexao = await ConexaoDoDispositivoAsync(dispositivoId, cancellationToken);
        var lista = await PerguntarAsync<ListaProcessosAgente>(dispositivoId, conexao, MensagemListarProcessos,
            id => new PedidoListaParaAgente(id), LimitesGerenciamento.EsperaLista, cancellationToken);

        if (lista.Erro is { } erro)
        {
            throw new ConflitoException(erro);
        }

        return new ListaProcessosResponse(timeProvider.GetUtcNow(), lista.Processos);
    }

    public async Task<ListaServicosResponse> ListarServicosAsync(Guid dispositivoId, CancellationToken cancellationToken)
    {
        var conexao = await ConexaoDoDispositivoAsync(dispositivoId, cancellationToken);
        var lista = await PerguntarAsync<ListaServicosAgente>(dispositivoId, conexao, MensagemListarServicos,
            id => new PedidoListaParaAgente(id), LimitesGerenciamento.EsperaLista, cancellationToken);

        if (lista.Erro is { } erro)
        {
            throw new ConflitoException(erro);
        }

        return new ListaServicosResponse(timeProvider.GetUtcNow(), lista.Servicos);
    }

    public Task<ResultadoAcaoGerenciamentoResponse> EncerrarProcessoAsync(
        Guid dispositivoId, int pid, EncerrarProcessoRequest request, string? ip, CancellationToken cancellationToken)
    {
        if (pid <= 0)
        {
            throw new RegraNegocioException("PID inválido.");
        }

        var nome = request.Nome.Trim();
        ValidarNome(nome, "processo");
        return AgirAsync(dispositivoId, request.Motivo, ip,
            id => new AcaoGerenciamentoParaAgente(id, "ENCERRAR_PROCESSO", null, pid, nome, request.IniciadoEm),
            $"Encerrar o processo \"{nome}\" ({pid})", AcoesAuditoria.ProcessoEncerrado, cancellationToken);
    }

    public Task<ResultadoAcaoGerenciamentoResponse> AlterarServicoAsync(
        Guid dispositivoId, string servico, AcaoServicoRequest request, string? ip, CancellationToken cancellationToken)
    {
        var nome = servico.Trim();
        ValidarNome(nome, "serviço");
        var (acaoAgente, verbo, acaoAuditoria) = AcoesServico.TryGetValue(request.Acao, out var acao)
            ? acao
            : throw new RegraNegocioException("A ação deve ser INICIAR, PARAR ou REINICIAR.");

        return AgirAsync(dispositivoId, request.Motivo, ip,
            id => new AcaoGerenciamentoParaAgente(id, acaoAgente, nome, null, null, null),
            $"{verbo} o serviço \"{nome}\"", acaoAuditoria, cancellationToken);
    }

    public void ReceberProcessos(Guid dispositivoId, ListaProcessosAgente lista) => Receber(dispositivoId, lista.PedidoId, lista);

    public void ReceberServicos(Guid dispositivoId, ListaServicosAgente lista) => Receber(dispositivoId, lista.PedidoId, lista);

    public void ReceberResultado(Guid dispositivoId, ResultadoAcaoAgente resultado) => Receber(dispositivoId, resultado.PedidoId, resultado);

    // ---------- Apoio ----------

    private void Receber<T>(Guid dispositivoId, Guid pedidoId, T resposta) where T : class
    {
        if (!pedidos.Responder(dispositivoId, pedidoId, resposta))
        {
            // Atrasada (o técnico já recebeu "sem resposta") ou de um pedido que não é deste dispositivo.
            logger.LogWarning("Resposta ignorada do dispositivo {DispositivoId} para o pedido {PedidoId}.", dispositivoId, pedidoId);
        }
    }

    private async Task<ResultadoAcaoGerenciamentoResponse> AgirAsync(
        Guid dispositivoId,
        string motivoInformado,
        string? ip,
        Func<Guid, AcaoGerenciamentoParaAgente> criar,
        string descricao,
        string acaoAuditoria,
        CancellationToken cancellationToken)
    {
        Usuario usuario;
        try
        {
            usuario = await permissoes.GarantirPodeAgirAsync(cancellationToken);
        }
        catch (AcessoNegadoException)
        {
            await auditoria.RegistrarAsync(AcoesAuditoria.GerenciamentoNegado,
                $"Tentativa sem a permissão 'Gerenciamento remoto': {descricao}.", null, dispositivoId, ip, cancellationToken);
            throw;
        }

        var motivo = motivoInformado.Trim();
        if (motivo.Length < 5)
        {
            throw new RegraNegocioException("O motivo deve ter entre 5 e 500 caracteres.");
        }

        var dispositivo = await ObterAtivoAsync(dispositivoId, cancellationToken);
        if (!dispositivo.GerenciamentoRemotoHabilitado)
        {
            throw new RegraNegocioException(
                "O gerenciamento de processos e serviços não está liberado neste computador. Ele é liberado na instalação do agente " +
                "(GERENCIAMENTO_REMOTO=1) por um administrador da máquina.");
        }

        var conexao = conexoes.UltimaConexao(dispositivoId) ?? throw new ConflitoException("O computador está offline.");
        var contexto = $"{descricao} em '{dispositivo.Hostname}' por {usuario.Nome}. Motivo: {Resumir(motivo, 200)}.";

        // Daqui em diante o resultado sempre vai para a auditoria, mesmo que o navegador desista da requisição.
        ResultadoAcaoAgente resultado;
        try
        {
            resultado = await PerguntarAsync<ResultadoAcaoAgente>(dispositivoId, conexao, MensagemExecutarAcao, id => criar(id),
                LimitesGerenciamento.EsperaAcao, CancellationToken.None);
        }
        catch (AppException e) when (e is SemRespostaDoAgenteException or ConflitoException)
        {
            await auditoria.RegistrarAsync(AcoesAuditoria.AcaoGerenciamentoFalhou, $"{contexto} Sem resultado: {e.Message}",
                usuario.Id, dispositivoId, ip, CancellationToken.None);
            throw;
        }

        await auditoria.RegistrarAsync(resultado.Sucesso ? acaoAuditoria : AcoesAuditoria.AcaoGerenciamentoFalhou,
            $"{contexto} Resultado: {Resumir(resultado.Mensagem, 500)}", usuario.Id, dispositivoId, ip, CancellationToken.None);

        logger.LogInformation("Gerenciamento remoto em {DispositivoId} por {UsuarioId}: {Descricao} → {Sucesso}.",
            dispositivoId, usuario.Id, descricao, resultado.Sucesso);
        return new ResultadoAcaoGerenciamentoResponse(resultado.Sucesso, resultado.Mensagem, resultado.EstadoServico);
    }

    private async Task<T> PerguntarAsync<T>(
        Guid dispositivoId, string conexao, string mensagem, Func<Guid, object> criar, TimeSpan limite, CancellationToken cancellationToken)
        where T : class
    {
        var pedidoId = pedidos.Abrir<T>(dispositivoId, conexao);
        var espera = pedidos.EsperarAsync<T>(pedidoId, limite, cancellationToken);
        try
        {
            await hub.Clients.Client(conexao).SendAsync(mensagem, criar(pedidoId), CancellationToken.None);
        }
        catch (Exception e)
        {
            logger.LogWarning("Falha ao enviar {Mensagem} a {DispositivoId}: {Erro}", mensagem, dispositivoId, e.Message);
            pedidos.Desistir(pedidoId, "Não foi possível enviar o pedido ao computador.");
        }

        // A conexão pode ter caído entre a escolha e o envio: aí ninguém vai responder.
        if (!conexoes.EstaConectada(dispositivoId, conexao))
        {
            pedidos.FalharDaConexao(conexao);
        }

        return await espera;
    }

    private async Task<string> ConexaoDoDispositivoAsync(Guid dispositivoId, CancellationToken cancellationToken)
    {
        await ObterAtivoAsync(dispositivoId, cancellationToken);
        return conexoes.UltimaConexao(dispositivoId) ?? throw new ConflitoException("O computador está offline.");
    }

    private async Task<Dispositivo> ObterAtivoAsync(Guid dispositivoId, CancellationToken cancellationToken)
    {
        var dispositivo = await dispositivos.ObterPorIdAsync(dispositivoId, cancellationToken)
            ?? throw new RecursoNaoEncontradoException($"Dispositivo {dispositivoId} não encontrado.");

        return dispositivo.Ativo ? dispositivo : throw new RegraNegocioException("Dispositivo revogado.");
    }

    private static void ValidarNome(string nome, string tipo)
    {
        if (nome.Length == 0 || nome.Length > LimitesGerenciamento.MaximoCaracteresNome || nome.Any(char.IsControl)
            || nome.IndexOfAny(['\\', '/']) >= 0)
        {
            throw new RegraNegocioException($"Nome de {tipo} inválido.");
        }
    }

    private static string Resumir(string texto, int maximo) => texto.Length > maximo ? texto[..maximo] + "…" : texto;
}
