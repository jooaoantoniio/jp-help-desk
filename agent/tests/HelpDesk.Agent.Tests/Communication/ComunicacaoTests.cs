using System.Net;
using System.Text;
using HelpDesk.Agent.Communication;
using HelpDesk.Agent.Core.Contratos;
using Microsoft.Extensions.Logging;

namespace HelpDesk.Agent.Tests.Communication;

public class PoliticaReconexaoTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(3, 8)]
    [InlineData(6, 60)]   // 64 s limitado ao teto
    [InlineData(500, 60)] // sem overflow
    public void Atraso_cresce_exponencialmente_ate_o_teto(int tentativa, double esperado)
    {
        var atraso = PoliticaReconexao.Atraso(tentativa, 1, 60, sorteio: () => 0.5); // 0.5 = sem variação

        Assert.Equal(esperado, atraso.TotalSeconds, precision: 6);
    }

    [Fact]
    public void Variacao_fica_entre_menos_e_mais_20_por_cento_sem_passar_do_teto()
    {
        Assert.Equal(8 * 0.8, PoliticaReconexao.Atraso(3, 1, 60, () => 0).TotalSeconds, 6);
        Assert.Equal(8 * 1.2, PoliticaReconexao.Atraso(3, 1, 60, () => 0.9999999999).TotalSeconds, 4);
        Assert.Equal(60, PoliticaReconexao.Atraso(10, 1, 60, () => 0.9999999999).TotalSeconds, 6);
    }
}

public class LogsRemotosTests
{
    [Fact]
    public void Somente_avisos_e_erros_vao_para_a_fila_e_categorias_do_canal_sao_ignoradas()
    {
        var fila = new FilaLogsRemotos();
        using var provedor = new RemotoLoggerProvider(fila, TimeProvider.System);

        var logger = provedor.CreateLogger("HelpDesk.Agent.Communication.AgenteRuntime");
        logger.LogInformation("informativo");
        logger.LogWarning("aviso");
        logger.LogError(new InvalidOperationException("detalhe"), "erro");
        logger.LogCritical("crítico");
        provedor.CreateLogger("Microsoft.AspNetCore.SignalR.Client.HubConnection").LogError("ignorado");

        var lote = fila.RetirarLote(10);

        Assert.Equal(["WARNING", "ERROR", "CRITICAL"], lote.Select(l => l.Nivel));
        Assert.Equal("erro [InvalidOperationException: detalhe]", lote[1].Mensagem);
        Assert.All(lote, l => Assert.Equal("HelpDesk.Agent.Communication.AgenteRuntime", l.Origem));
    }

    [Fact]
    public void Fila_cheia_descarta_os_mais_antigos_e_lote_respeita_o_maximo()
    {
        var fila = new FilaLogsRemotos(capacidade: 3);
        for (var i = 1; i <= 5; i++)
        {
            fila.Enfileirar(new LogAgenteEntrada("ERROR", "t", $"m{i}", DateTimeOffset.UtcNow));
        }

        Assert.Equal(["m3", "m4"], fila.RetirarLote(2).Select(l => l.Mensagem));
        Assert.Equal(["m5"], fila.RetirarLote(50).Select(l => l.Mensagem));
    }
}

/// <summary>Como as respostas do servidor viram decisões do agente (repetir, esperar ou parar).</summary>
public class ClienteApiAgenteTests
{
    private static readonly IdentificacaoAgente Dados = new("PC01", null, "Microsoft Windows 11 Pro", "10.0.26100.1", "Client", "X64", "1.0.0");

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, typeof(TokenRegistroRecusadoException))]
    [InlineData(HttpStatusCode.Conflict, typeof(ChaveJaRegistradaException))]
    [InlineData(HttpStatusCode.BadRequest, typeof(DadosRecusadosException))]
    [InlineData(HttpStatusCode.ServiceUnavailable, typeof(FalhaTemporariaException))]
    [InlineData(HttpStatusCode.TooManyRequests, typeof(FalhaTemporariaException))]
    public async Task Registro_classifica_as_respostas_de_erro(HttpStatusCode status, Type esperado)
    {
        var cliente = Cliente(_ => Problema(status, "motivo do servidor"));
        using var chave = new ChaveDeTeste();

        var erro = await Assert.ThrowsAnyAsync<Exception>(() => cliente.RegistrarAsync("jpa_x", chave, Dados, CancellationToken.None));

        Assert.IsType(esperado, erro);
        Assert.Contains(status == HttpStatusCode.ServiceUnavailable || status == HttpStatusCode.TooManyRequests ? "HTTP" : "motivo do servidor", erro.Message);
    }

    [Fact]
    public async Task Autenticacao_403_significa_dispositivo_revogado()
    {
        var cliente = Cliente(requisicao => requisicao.RequestUri!.AbsolutePath.EndsWith("desafio")
            ? Json("""{ "desafio": "abc", "expiraEm": "2030-01-01T00:00:00Z" }""")
            : Problema(HttpStatusCode.Forbidden, "Dispositivo revogado pelo administrador."));
        using var chave = new ChaveDeTeste();

        await Assert.ThrowsAsync<DispositivoRevogadoException>(() => cliente.AutenticarAsync(Guid.NewGuid(), chave, CancellationToken.None));
    }

    [Fact]
    public async Task Autenticacao_envia_o_desafio_assinado_com_a_mensagem_do_protocolo()
    {
        var id = Guid.NewGuid();
        string? corpoAutenticacao = null;
        var cliente = Cliente(requisicao =>
        {
            if (requisicao.RequestUri!.AbsolutePath.EndsWith("desafio"))
            {
                return Json("""{ "desafio": "nonce-1", "expiraEm": "2030-01-01T00:00:00Z" }""");
            }

            corpoAutenticacao = requisicao.Content!.ReadAsStringAsync().Result;
            return Json("""{ "token": "jwt", "expiraEm": "2030-01-01T00:00:00Z" }""");
        });
        using var chave = new ChaveDeTeste();

        var resposta = await cliente.AutenticarAsync(id, chave, CancellationToken.None);

        Assert.Equal("jwt", resposta.Token);
        using var json = System.Text.Json.JsonDocument.Parse(corpoAutenticacao!);
        var assinatura = Convert.FromBase64String(json.RootElement.GetProperty("assinatura").GetString()!);
        Assert.True(chave.Verificar(ProtocoloAgente.MensagemDesafio(id, "nonce-1"), assinatura));
    }

    private static ClienteApiAgente Cliente(Func<HttpRequestMessage, HttpResponseMessage> responder) =>
        new(new HttpClient(new HandlerFalso(responder)) { BaseAddress = new Uri("https://helpdesk.teste/") });

    internal static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    internal static HttpResponseMessage Problema(HttpStatusCode status, string detalhe) =>
        Json($$"""{ "title": "erro", "status": {{(int)status}}, "detail": "{{detalhe}}" }""", status);
}

internal sealed class HandlerFalso(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
{
    public List<string> Rotas { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (Rotas)
        {
            Rotas.Add(request.RequestUri!.AbsolutePath);
        }

        return Task.FromResult(responder(request));
    }
}
