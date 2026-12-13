using System.Net;
using HelpDesk.Agent.Communication;
using HelpDesk.Agent.Core.Armazenamento;
using HelpDesk.Agent.Core.Configuracao;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.Extensions.Logging.Abstractions;

namespace HelpDesk.Agent.Tests.Communication;

/// <summary>
/// Decisões do runtime diante das respostas do servidor (registro). O ciclo completo contra a API real
/// — conexão WSS, heartbeat, reconexão e revogação — está em JpHelpDesk.Api.Tests/Integracao/AgenteRealTests.
/// </summary>
public class AgenteRuntimeTests
{
    private const string Servidor = "https://helpdesk.teste/";

    [Fact]
    public async Task Servidor_http_remoto_nunca_e_contatado()
    {
        var handler = new HandlerFalso(_ => throw new InvalidOperationException("não deveria chamar o servidor"));
        var (runtime, _, _) = Criar(handler, new ConfiguracaoEmMemoria("http://helpdesk.teste", "jpa_x"));

        await ExecutarAteAsync(runtime, SituacaoAgente.ConfiguracaoInvalida);

        Assert.Empty(handler.Rotas);
    }

    [Fact]
    public async Task Token_recusado_aguarda_correcao_sem_insistir()
    {
        var handler = new HandlerFalso(_ => ClienteApiAgenteTests.Problema(HttpStatusCode.Unauthorized, "Token inválido"));
        var (runtime, config, estado) = Criar(handler, new ConfiguracaoEmMemoria(Servidor, "jpa_x"));

        await ExecutarAteAsync(runtime, SituacaoAgente.ConfiguracaoInvalida, esperarDepois: TimeSpan.FromMilliseconds(500));

        Assert.Single(handler.Rotas); // uma tentativa e espera (minutos), sem martelar o servidor
        Assert.Null(estado.Atual);
        Assert.Equal("jpa_x", config.Atual.TokenRegistro); // o token só sai do disco após registro com sucesso
    }

    [Fact]
    public async Task Falha_temporaria_repete_e_depois_registra_salva_estado_e_apaga_o_token()
    {
        var id = Guid.NewGuid();
        var chamadas = 0;
        var handler = new HandlerFalso(_ => Interlocked.Increment(ref chamadas) <= 2
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : ClienteApiAgenteTests.Json($$"""{ "dispositivoId": "{{id}}" }""", HttpStatusCode.Created));
        var (runtime, config, estado) = Criar(handler, new ConfiguracaoEmMemoria(Servidor, "jpa_x"));

        await ExecutarAteAsync(runtime, SituacaoAgente.Conectando);

        Assert.Equal(3, handler.Rotas.Count(r => r.EndsWith("registro")));
        Assert.Equal(id, estado.Atual?.DispositivoId);
        Assert.Equal(Servidor, estado.Atual?.ServidorUrl);
        Assert.Null(config.Atual.TokenRegistro);
    }

    [Fact]
    public async Task Chave_ja_registrada_gera_chave_nova_e_registra_de_novo()
    {
        var id = Guid.NewGuid();
        var chamadas = 0;
        var handler = new HandlerFalso(_ => Interlocked.Increment(ref chamadas) == 1
            ? ClienteApiAgenteTests.Problema(HttpStatusCode.Conflict, "Esta chave já pertence a um dispositivo registrado.")
            : ClienteApiAgenteTests.Json($$"""{ "dispositivoId": "{{id}}" }""", HttpStatusCode.Created));
        var chaves = new ProvedorChaveDeTeste();
        var (runtime, _, estado) = Criar(handler, new ConfiguracaoEmMemoria(Servidor, "jpa_x"), chaves);

        await ExecutarAteAsync(runtime, SituacaoAgente.Conectando);

        Assert.Equal(2, chaves.Criadas);
        Assert.Equal(id, estado.Atual?.DispositivoId);
    }

    [Fact]
    public async Task Ja_registrado_nao_usa_token_e_vai_direto_conectar()
    {
        var handler = new HandlerFalso(_ => throw new HttpRequestException("sem rede"));
        var estado = new EstadoEmMemoria { Atual = new EstadoAgente(Guid.NewGuid(), Servidor, DateTimeOffset.UtcNow) };
        var (runtime, _, _) = Criar(handler, new ConfiguracaoEmMemoria(Servidor, null), estado: estado);

        await ExecutarAteAsync(runtime, SituacaoAgente.AguardandoReconexao);

        Assert.DoesNotContain(handler.Rotas, r => r.EndsWith("registro"));
    }

    private static (AgenteRuntime, ConfiguracaoEmMemoria, EstadoEmMemoria) Criar(
        HandlerFalso handler, ConfiguracaoEmMemoria config, ProvedorChaveDeTeste? chaves = null, EstadoEmMemoria? estado = null)
    {
        estado ??= new EstadoEmMemoria();
        var opcoes = new OpcoesAgente { AtrasoInicialReconexaoSegundos = 0.05, AtrasoMaximoReconexaoSegundos = 0.1 };
        var runtime = new AgenteRuntime(opcoes, config, estado, chaves ?? new ProvedorChaveDeTeste(), new SistemaDeTeste(),
            new ColetorInventarioDeTeste(), new TerminalRemoto(config, new ExecutorDeTeste(), TimeProvider.System, NullLogger<TerminalRemoto>.Instance),
            new TravaAcessoNaoAssistido(config), new AcessoRemotoDeTeste(),
            new GerenciamentoRemoto(new GerenciadorDeTeste(), new TravaGerenciamentoRemoto(config), NullLogger<GerenciamentoRemoto>.Instance),
            new TransferenciaArquivos(new ArquivosDeTeste(), new TravaTransferenciaArquivos(config), TimeProvider.System,
                NullLogger<TransferenciaArquivos>.Instance),
            new FilaLogsRemotos(), new FilaMetricas(), new TransporteFalso(handler), TimeProvider.System, NullLogger<AgenteRuntime>.Instance);
        return (runtime, config, estado);
    }

    /// <summary>Executa até a situação esperada e cancela (o runtime nunca termina sozinho).</summary>
    private static async Task ExecutarAteAsync(AgenteRuntime runtime, SituacaoAgente esperada, TimeSpan? esperarDepois = null)
    {
        var chegou = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runtime.SituacaoAlterada += s =>
        {
            if (s == esperada)
            {
                chegou.TrySetResult();
            }
        };

        using var cancelamento = new CancellationTokenSource();
        var execucao = runtime.ExecutarAsync(cancelamento.Token);
        await chegou.Task.WaitAsync(TimeSpan.FromSeconds(10));
        if (esperarDepois is not null)
        {
            await Task.Delay(esperarDepois.Value);
        }

        await cancelamento.CancelAsync();
        await execucao.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(SituacaoAgente.Encerrado, runtime.Situacao);
    }

    private sealed class TransporteFalso(HttpMessageHandler handler) : ITransporteAgente
    {
        public HttpMessageHandler CriarHandler() => handler;

        // Hub: falha imediata (sem rede de verdade) para o teste observar o ciclo de reconexão.
        public void ConfigurarHub(HttpConnectionOptions opcoes) =>
            opcoes.WebSocketFactory = (_, _) => throw new HttpRequestException("sem rede (teste)");
    }
}
