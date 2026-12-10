using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

namespace JpHelpDesk.Api.Tests.Integracao;

/// <summary>
/// Remote Management, Fase 2: recebimento do inventário (só token de agente, com limites), leitura pela
/// equipe, substituição da fotografia e pedido de coleta. O ciclo com o agente real está em AgenteRealTests.
/// </summary>
public class InventarioTests(ApiFactory api)
{
    private const string Rota = "/api/agentes/inventario";

    [Fact]
    public async Task Inventario_enviado_pelo_agente_aparece_para_a_equipe()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var cliente = api.ClienteComToken(await agente.ObterTokenAsync());

        await (await cliente.PostAsJsonAsync(Rota, Inventario())).EsperarAsync(HttpStatusCode.NoContent);

        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);
        var inv = await (await tecnico.GetAsync($"/api/dispositivos/{agente.DispositivoId}/inventario")).EsperarAsync(HttpStatusCode.OK);

        Assert.Equal("Dell Inc.", inv.GetProperty("hardware").GetProperty("fabricante").GetString());
        Assert.Equal(16L << 30, inv.GetProperty("hardware").GetProperty("memoriaTotalBytes").GetInt64());
        Assert.Equal(@"EMPRESA\ana", inv.GetProperty("usuarios")[0].GetProperty("usuario").GetString());
        Assert.Equal("SSD", inv.GetProperty("discos")[0].GetProperty("tipoMidia").GetString());
        Assert.Equal("C:", inv.GetProperty("volumes")[0].GetProperty("letra").GetString());
        Assert.Equal("2024-08-11", inv.GetProperty("softwares")[0].GetProperty("instaladoEm").GetString());

        // Endereço inválido enviado pela máquina é descartado; o válido fica no formato canônico.
        var rede = inv.GetProperty("redes")[0];
        Assert.Equal(["192.168.0.10"], rede.GetProperty("ipv4").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["2804:14c::10"], rede.GetProperty("ipv6").EnumerateArray().Select(e => e.GetString()));
        // O índice da placa (%16) só faz sentido na máquina de origem e não é gravado.
        Assert.Equal(["192.168.0.1", "fe80::1"], rede.GetProperty("gateways").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Novo_inventario_substitui_o_anterior_por_inteiro()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var cliente = api.ClienteComToken(await agente.ObterTokenAsync());
        await (await cliente.PostAsJsonAsync(Rota, Inventario())).EsperarAsync(HttpStatusCode.NoContent);

        var segundo = Inventario(softwares: [Software("Somente este")], volumes: []);
        await (await cliente.PostAsJsonAsync(Rota, segundo)).EsperarAsync(HttpStatusCode.NoContent);

        var inv = await ObterAsync(agente.DispositivoId);
        Assert.Equal(["Somente este"], inv.GetProperty("softwares").EnumerateArray().Select(s => s.GetProperty("nome").GetString()));
        Assert.Equal(0, inv.GetProperty("volumes").GetArrayLength());
    }

    [Fact]
    public async Task Sem_inventario_ainda_responde_204_e_dispositivo_inexistente_404()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);

        await (await tecnico.GetAsync($"/api/dispositivos/{agente.DispositivoId}/inventario")).EsperarAsync(HttpStatusCode.NoContent);
        await (await tecnico.GetAsync($"/api/dispositivos/{Guid.NewGuid()}/inventario")).EsperarAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Usuario_comum_nao_ve_inventario()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var usuario = await api.ClienteComoAsync(ApiFactory.Usuario);

        await (await usuario.GetAsync($"/api/dispositivos/{agente.DispositivoId}/inventario")).EsperarAsync(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData(ApiFactory.Admin)]
    [InlineData(ApiFactory.Tecnico)]
    public async Task Token_de_usuario_nao_grava_inventario(string email)
    {
        var cliente = await api.ClienteComoAsync(email);

        var resposta = await cliente.PostAsJsonAsync(Rota, Inventario());

        Assert.Contains(resposta.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
    }

    [Fact]
    public async Task Sem_token_recebe_401()
    {
        var resposta = await api.CreateClient().PostAsJsonAsync(Rota, Inventario());
        await resposta.EsperarAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Dispositivo_revogado_nao_grava_inventario_mesmo_com_token_valido()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var cliente = api.ClienteComToken(await agente.ObterTokenAsync());
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        await (await admin.DeleteAsync($"/api/dispositivos/{agente.DispositivoId}")).EsperarAsync(HttpStatusCode.NoContent);

        var resposta = await cliente.PostAsJsonAsync(Rota, Inventario());

        await resposta.EsperarAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Limites_sao_aplicados()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var cliente = api.ClienteComToken(await agente.ObterTokenAsync());

        var muitos = Inventario(softwares: [.. Enumerable.Range(0, 3001).Select(i => Software($"App {i}"))]);
        var problema = await (await cliente.PostAsJsonAsync(Rota, muitos)).EsperarAsync(HttpStatusCode.BadRequest);
        Assert.Contains("No máximo 3000 programas.", problema.ErrosDoCampo("softwares"));

        var nomeLongo = Inventario(softwares: [Software(new string('x', 256))]);
        await (await cliente.PostAsJsonAsync(Rota, nomeLongo)).EsperarAsync(HttpStatusCode.BadRequest);

        // Corpo acima de 2 MB: quem recusa é o Kestrel (413), e o servidor em memória dos testes não aplica
        // esse limite. Aqui confere-se que o endpoint o declara; o 413 real é verificado contra o Kestrel
        // no teste de aceite da Fase 2.
        var limite = typeof(Controllers.AgenteInventarioController).GetMethod(nameof(Controllers.AgenteInventarioController.Registrar))!
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute), false)
            .Cast<Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute>()
            .Single();
        Assert.Equal(2 * 1024 * 1024, ((Microsoft.AspNetCore.Http.Metadata.IRequestSizeLimitMetadata)limite).MaxRequestBodySize);
    }

    [Fact]
    public async Task Pedido_de_coleta_para_dispositivo_offline_responde_409()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);

        var problema = await (await tecnico.PostAsync($"/api/dispositivos/{agente.DispositivoId}/inventario/solicitacoes", null))
            .EsperarAsync(HttpStatusCode.Conflict);

        Assert.Contains("offline", problema.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Pedido_de_coleta_chega_ao_agente_conectado_e_fica_na_auditoria()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarAsync(await agente.ObterTokenAsync());
        var recebido = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        conexao.On("SolicitarInventario", () => recebido.TrySetResult());
        await Esperar.AteAsync(async () => (await agente.ObterComoEquipeAsync()).GetProperty("online").GetBoolean());

        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);
        await (await tecnico.PostAsync($"/api/dispositivos/{agente.DispositivoId}/inventario/solicitacoes", null))
            .EsperarAsync(HttpStatusCode.Accepted);

        await recebido.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        var auditoria = await admin.GetFromJsonAsync<JsonElement>($"/api/dispositivos/auditoria?dispositivoId={agente.DispositivoId}");
        Assert.Contains(auditoria.GetProperty("itens").EnumerateArray(), e =>
            e.GetProperty("acao").GetString() == "INVENTARIO_SOLICITADO"
            && e.GetProperty("usuario").GetProperty("nome").GetString()!.Length > 0);
    }

    [Fact]
    public async Task Usuario_comum_nao_pede_coleta()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var usuario = await api.ClienteComoAsync(ApiFactory.Usuario);

        await (await usuario.PostAsync($"/api/dispositivos/{agente.DispositivoId}/inventario/solicitacoes", null))
            .EsperarAsync(HttpStatusCode.Forbidden);
    }

    // ---------- Apoio ----------

    private async Task<JsonElement> ObterAsync(Guid id)
    {
        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);
        return await (await tecnico.GetAsync($"/api/dispositivos/{id}/inventario")).EsperarAsync(HttpStatusCode.OK);
    }

    private static object Software(string nome, string? fabricante = "Fabricante") => new
    {
        nome,
        versao = "1.0",
        fabricante,
        instaladoEm = "2024-08-11",
        escopo = "Máquina",
        arquitetura = "64 bits"
    };

    private static object Rede() => new
    {
        nome = "Ethernet",
        descricao = "Intel(R) Ethernet Connection",
        mac = "AA-BB-CC-DD-EE-FF",
        ipv4 = new[] { "192.168.0.10", "não-é-ip", "2804:14c::99" },
        ipv6 = new[] { "2804:014c:0000::0010" },
        gateways = new[] { "192.168.0.1", "fe80::1%16" },
        velocidadeMbps = 1000
    };

    private static object Inventario(object[]? softwares = null, object[]? volumes = null, object[]? redes = null) => new
    {
        coletadoEm = DateTimeOffset.UtcNow,
        hardware = new
        {
            fabricante = "Dell Inc.",
            modelo = "OptiPlex 7090",
            numeroSerie = "ABC1234",
            processador = "Intel(R) Core(TM) i7-11700 CPU @ 2.50GHz",
            nucleosFisicos = 8,
            processadoresLogicos = 16,
            memoriaTotalBytes = 16L << 30
        },
        usuarios = new[] { new { usuario = @"EMPRESA\ana", tipoSessao = "Console", ativa = true } },
        discos = new[] { new { modelo = "Samsung SSD 980", tamanhoBytes = 500L * 1000 * 1000 * 1000, tipoMidia = "SSD", barramento = "NVMe" } },
        volumes = volumes ?? [new { letra = "C:", rotulo = "Sistema", sistemaArquivos = "NTFS", tamanhoBytes = 500L << 30, livreBytes = 200L << 30 }],
        redes = redes ?? [Rede()],
        softwares = softwares ?? [Software("7-Zip 24.08 (x64)")]
    };
}
