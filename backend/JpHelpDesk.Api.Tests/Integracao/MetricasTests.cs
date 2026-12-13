using System.Net;
using System.Text.Json;
using JpHelpDesk.Api.Data;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Services.Agentes;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace JpHelpDesk.Api.Tests.Integracao;

/// <summary>
/// Remote Management, Fase 5 (parte 5c): monitoramento contínuo. O agente manda lotes de amostras pelo hub; o
/// servidor descarta uma a uma as que estão fora das regras, resume o período em pontos no banco e apaga o que
/// passa de 30 dias. O envio pelo runtime real do agente está em AgenteRealTests.
/// </summary>
public class MetricasTests(ApiFactory api)
{
    [Fact]
    public async Task Amostras_enviadas_pelo_agente_aparecem_no_historico_com_o_disco_mais_cheio()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarAsync(await agente.ObterTokenAsync());
        var agora = DateTimeOffset.UtcNow;

        await conexao.InvokeAsync("EnviarMetricas", new[]
        {
            Amostra(agora.AddMinutes(-3), 10, 40),
            Amostra(agora.AddMinutes(-2), 20, 50),
            Amostra(agora.AddMinutes(-1), 35.55, 61.24, Volume("C:", 100, 75), Volume("d:", 100, 10), Volume("E:", 100, 90))
        }, TestContext.Current.CancellationToken);

        var historico = await ObterAsync(agente, "1h");

        Assert.Equal("1h", historico.GetProperty("periodo").GetString());
        Assert.Equal(1, historico.GetProperty("minutosPorPonto").GetInt32());
        var pontos = historico.GetProperty("pontos").EnumerateArray().ToList();
        Assert.Equal(3, pontos.Count);
        Assert.Equal([10, 20, 35.6], pontos.Select(p => p.GetProperty("cpuMedia").GetDouble()));
        Assert.True(pontos[0].GetProperty("em").GetDateTimeOffset() < pontos[2].GetProperty("em").GetDateTimeOffset());

        var ultima = historico.GetProperty("ultima");
        Assert.Equal(35.6, ultima.GetProperty("cpuPercentual").GetDouble());
        Assert.Equal(61.2, ultima.GetProperty("memoriaPercentual").GetDouble());
        Assert.Equal(90, ultima.GetProperty("discoPercentual").GetDouble()); // D: com 10 de 100 livres
        Assert.Equal("D:", ultima.GetProperty("discoUnidade").GetString());
        Assert.Equal(JsonValueKind.Null, pontos[0].GetProperty("discoMaximo").ValueKind); // amostra sem volumes
    }

    [Fact]
    public async Task Amostras_fora_das_regras_sao_descartadas_sem_recusar_o_lote()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarAsync(await agente.ObterTokenAsync());
        var agora = DateTimeOffset.UtcNow;

        await conexao.InvokeAsync("EnviarMetricas", new object?[]
        {
            Amostra(agora.AddHours(-3), 1, 1),                   // mais velha que a fila do agente
            Amostra(agora.AddMinutes(10), 2, 2),                 // relógio adiantado demais
            Amostra(agora.AddMinutes(-5), 150, 2),               // CPU acima de 100
            Amostra(agora.AddMinutes(-4), 3, -1),                // memória negativa
            null,
            Amostra(agora.AddMinutes(-3), 30, 30, Volume("C:", 100, 50), Volume("XYZ", 100, 0), Volume("F:", 100, 200)),
            Amostra(agora.AddMinutes(-3).AddSeconds(10), 31, 31), // 10 s depois da anterior: colada demais
            Amostra(agora.AddMinutes(-2), 32, 32, Volume("G:", 100, 101)) // só um volume, e inválido
        }, TestContext.Current.CancellationToken);

        var pontos = (await ObterAsync(agente, "1h")).GetProperty("pontos").EnumerateArray().ToList();

        Assert.Equal(2, await ContarAsync(agente)); // nada fora da janela de 1 h foi guardado
        Assert.Equal(2, pontos.Count);
        Assert.Equal(30, pontos[0].GetProperty("cpuMedia").GetDouble());
        Assert.Equal(50, pontos[0].GetProperty("discoMaximo").GetDouble()); // volumes inválidos ficaram de fora
        Assert.Equal(JsonValueKind.Null, pontos[1].GetProperty("discoMaximo").ValueKind); // sem volume válido, sem disco
    }

    [Fact]
    public async Task Reenvio_do_mesmo_lote_nao_duplica_amostras()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarAsync(await agente.ObterTokenAsync());
        var agora = DateTimeOffset.UtcNow;
        var lote = new[] { Amostra(agora.AddMinutes(-2), 10, 10), Amostra(agora.AddMinutes(-1), 20, 20) };

        await conexao.InvokeAsync("EnviarMetricas", lote, TestContext.Current.CancellationToken);
        await conexao.InvokeAsync("EnviarMetricas", lote, TestContext.Current.CancellationToken); // a confirmação "se perdeu"

        Assert.Equal(2, await ContarAsync(agente));
    }

    [Fact]
    public async Task Lote_acima_do_limite_e_recusado()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarAsync(await agente.ObterTokenAsync());
        var agora = DateTimeOffset.UtcNow;
        var lote = Enumerable.Range(0, LimitesMetricas.MaximoPorEnvio + 1).Select(i => Amostra(agora.AddMinutes(-i - 1), 1, 1)).ToArray();

        var erro = await Assert.ThrowsAsync<HubException>(() =>
            conexao.InvokeAsync("EnviarMetricas", lote, TestContext.Current.CancellationToken));

        Assert.Contains("60", erro.Message);
        Assert.Equal(0, await ContarAsync(agente));
    }

    [Fact]
    public async Task Periodo_longo_resume_as_amostras_em_media_e_pico()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarAsync(await agente.ObterTokenAsync());
        // Quatro amostras dentro do mesmo ponto de 15 minutos.
        var inicio = MetricasService.AlinharAoPonto(DateTimeOffset.UtcNow.AddHours(-1), 15).AddMinutes(1);

        await conexao.InvokeAsync("EnviarMetricas", new[]
        {
            Amostra(inicio, 10, 40, Volume("C:", 100, 50)),
            Amostra(inicio.AddMinutes(1), 20, 50, Volume("C:", 100, 40)),
            Amostra(inicio.AddMinutes(2), 30, 60, Volume("C:", 100, 45)),
            Amostra(inicio.AddMinutes(3), 80, 50, Volume("C:", 100, 45))
        }, TestContext.Current.CancellationToken);

        var historico = await ObterAsync(agente, "24h");

        Assert.Equal(15, historico.GetProperty("minutosPorPonto").GetInt32());
        var ponto = Assert.Single(historico.GetProperty("pontos").EnumerateArray());
        Assert.Equal(inicio.AddMinutes(-1), ponto.GetProperty("em").GetDateTimeOffset());
        Assert.Equal(4, ponto.GetProperty("amostras").GetInt32());
        Assert.Equal(35, ponto.GetProperty("cpuMedia").GetDouble());
        Assert.Equal(80, ponto.GetProperty("cpuMaxima").GetDouble());
        Assert.Equal(50, ponto.GetProperty("memoriaMedia").GetDouble());
        Assert.Equal(60, ponto.GetProperty("memoriaMaxima").GetDouble());
        Assert.Equal(60, ponto.GetProperty("discoMaximo").GetDouble());

        // O início do período cai num múltiplo de 15 minutos.
        Assert.Equal(0, historico.GetProperty("inicio").GetDateTimeOffset().Minute % 15);
    }

    [Fact]
    public async Task Leitura_valida_periodo_dispositivo_e_perfil()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);
        var usuario = await api.ClienteComoAsync(ApiFactory.Usuario);

        var vazio = await (await tecnico.GetAsync($"/api/dispositivos/{agente.DispositivoId}/metricas")).EsperarAsync(HttpStatusCode.OK);
        var invalido = await (await tecnico.GetAsync($"/api/dispositivos/{agente.DispositivoId}/metricas?periodo=1ano"))
            .EsperarAsync(HttpStatusCode.BadRequest);

        Assert.Equal("24h", vazio.GetProperty("periodo").GetString());
        Assert.Equal(JsonValueKind.Null, vazio.GetProperty("ultima").ValueKind);
        Assert.Empty(vazio.GetProperty("pontos").EnumerateArray());
        Assert.Contains("1h, 24h, 7d, 30d", invalido.GetProperty("detail").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await tecnico.GetAsync($"/api/dispositivos/{Guid.NewGuid()}/metricas")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await usuario.GetAsync($"/api/dispositivos/{agente.DispositivoId}/metricas")).StatusCode);
    }

    [Fact]
    public async Task Limpeza_apaga_so_as_amostras_com_mais_de_30_dias()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var agora = DateTimeOffset.UtcNow;
        using (var escopo = api.Services.CreateScope())
        {
            var banco = escopo.ServiceProvider.GetRequiredService<AppDbContext>();
            banco.AmostrasMetricas.AddRange(
                new AmostraMetrica { DispositivoId = agente.DispositivoId, ColetadaEm = agora.AddDays(-31), CpuPercentual = 1, MemoriaPercentual = 1 },
                new AmostraMetrica { DispositivoId = agente.DispositivoId, ColetadaEm = agora.AddDays(-29), CpuPercentual = 2, MemoriaPercentual = 2 });
            await banco.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        using (var escopo = api.Services.CreateScope())
        {
            var apagadas = await escopo.ServiceProvider.GetRequiredService<IMetricasService>()
                .ApagarVencidasAsync(TestContext.Current.CancellationToken);
            Assert.True(apagadas >= 1);
        }

        Assert.Equal(1, await ContarAsync(agente));
        var pontos = (await ObterAsync(agente, "30d")).GetProperty("pontos").EnumerateArray().ToList();
        Assert.Equal(2, Assert.Single(pontos).GetProperty("cpuMedia").GetDouble());
    }

    private async Task<JsonElement> ObterAsync(AgenteDeTeste agente, string periodo)
    {
        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);
        return await (await tecnico.GetAsync($"/api/dispositivos/{agente.DispositivoId}/metricas?periodo={periodo}"))
            .EsperarAsync(HttpStatusCode.OK);
    }

    private async Task<int> ContarAsync(AgenteDeTeste agente)
    {
        using var escopo = api.Services.CreateScope();
        return await escopo.ServiceProvider.GetRequiredService<AppDbContext>().AmostrasMetricas
            .CountAsync(a => a.DispositivoId == agente.DispositivoId, TestContext.Current.CancellationToken);
    }

    private static object Amostra(DateTimeOffset em, double cpu, double memoria, params object[] volumes) =>
        new { coletadaEm = em, cpuPercentual = cpu, memoriaPercentual = memoria, volumes };

    private static object Volume(string unidade, long total, long livre) =>
        new { unidade, totalBytes = total, livreBytes = livre };
}
