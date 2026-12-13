using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JpHelpDesk.Api.Data;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Services.Agentes;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace JpHelpDesk.Api.Tests.Integracao;

/// <summary>
/// Remote Management, Fase 5 (parte 5d): alertas e chamados automáticos. Cada teste monta a situação no banco (último
/// contato antigo, amostras altas, serviço parado há minutos) e chama uma rodada de avaliação, como o relógio de 1
/// minuto faria. As regras são globais: todos os testes que avaliam ficam nesta classe (o xUnit roda os testes de uma
/// classe um de cada vez) e devolvem as regras ao padrão.
/// </summary>
public class AlertasTests(ApiFactory api)
{
    // ---------- Regras ----------

    [Fact]
    public async Task Regras_padrao_e_so_o_admin_altera_dentro_das_faixas()
    {
        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        var usuario = await api.ClienteComoAsync(ApiFactory.Usuario);

        var regras = await (await tecnico.GetAsync("/api/alertas/regras")).EsperarAsync(HttpStatusCode.OK);
        var cpu = regras.EnumerateArray().Single(r => r.GetProperty("tipo").GetString() == "CPU");
        Assert.Equal(5, regras.GetArrayLength());
        Assert.True(cpu.GetProperty("ativa").GetBoolean());
        Assert.Equal(90, cpu.GetProperty("limitePercentual").GetInt32());
        Assert.Equal(10, cpu.GetProperty("duracaoMinutos").GetInt32());
        Assert.Equal(60, cpu.GetProperty("duracaoMaximaMinutos").GetInt32());

        Assert.Equal(HttpStatusCode.Forbidden, (await usuario.GetAsync("/api/alertas/regras")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await tecnico.PutAsJsonAsync("/api/alertas/regras/CPU", new { ativa = true, limitePercentual = 80, duracaoMinutos = 5 })).StatusCode);
        await (await admin.PutAsJsonAsync("/api/alertas/regras/CPU", new { ativa = true, limitePercentual = 40, duracaoMinutos = 5 }))
            .EsperarAsync(HttpStatusCode.BadRequest);
        await (await admin.PutAsJsonAsync("/api/alertas/regras/OFFLINE", new { ativa = true, duracaoMinutos = 1 }))
            .EsperarAsync(HttpStatusCode.BadRequest);
        await (await admin.PutAsJsonAsync("/api/alertas/regras/MEMORIA", new { ativa = true, duracaoMinutos = 5 }))
            .EsperarAsync(HttpStatusCode.BadRequest); // sem limite
        await (await admin.PutAsJsonAsync("/api/alertas/regras/NADA", new { ativa = true, duracaoMinutos = 5 }))
            .EsperarAsync(HttpStatusCode.BadRequest);

        try
        {
            var alterada = await (await admin.PutAsJsonAsync("/api/alertas/regras/CPU", new { ativa = false, limitePercentual = 80, duracaoMinutos = 5 }))
                .EsperarAsync(HttpStatusCode.OK);
            Assert.False(alterada.GetProperty("ativa").GetBoolean());
            Assert.Equal(80, alterada.GetProperty("limitePercentual").GetInt32());
            Assert.Equal("Administrador", alterada.GetProperty("atualizadaPor").GetString());

            var auditoria = await (await admin.GetAsync("/api/dispositivos/auditoria?tamanhoPagina=50")).EsperarAsync(HttpStatusCode.OK);
            Assert.Contains(auditoria.GetProperty("itens").EnumerateArray(),
                e => e.GetProperty("detalhes").GetString()!.Contains("ativa, 90%, 10 min → desligada, 80%, 5 min"));
        }
        finally
        {
            await RestaurarRegrasAsync();
        }
    }

    // ---------- Offline ----------

    [Fact]
    public async Task Offline_abre_chamado_ligado_ao_computador_e_volta_online_resolve_os_dois()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        await UltimoContatoAsync(agente, TimeSpan.FromMinutes(15));

        await AvaliarAsync();

        var alerta = await AlertaAbertoAsync(agente, "OFFLINE");
        Assert.Contains("sem contato com o servidor há 15 minutos", alerta.GetProperty("descricao").GetString());
        var chamadoId = alerta.GetProperty("chamadoId").GetInt32();
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        var chamado = await (await admin.GetAsync($"/api/chamados/{chamadoId}")).EsperarAsync(HttpStatusCode.OK);
        Assert.Equal("ABERTO", chamado.GetProperty("status").GetString());
        Assert.Equal("ALTA", chamado.GetProperty("prioridade").GetString());
        Assert.Equal("Monitoramento", chamado.GetProperty("categoria").GetProperty("nome").GetString());
        Assert.Equal("Monitoramento automático", chamado.GetProperty("solicitante").GetProperty("nome").GetString());
        Assert.Equal(agente.DispositivoId, chamado.GetProperty("dispositivo").GetProperty("id").GetGuid());
        Assert.Equal($"[Alerta] {agente.Hostname}: offline", chamado.GetProperty("titulo").GetString());

        // Outra rodada com a situação igual não abre mais nada.
        await AvaliarAsync();
        Assert.Single((await AlertasAsync(agente)).GetProperty("abertos").EnumerateArray());

        await agente.ConectarComTerminalAsync(liberado: false);
        await AvaliarAsync();

        var alertas = await AlertasAsync(agente);
        Assert.Empty(alertas.GetProperty("abertos").EnumerateArray());
        var resolvido = Assert.Single(alertas.GetProperty("resolvidos").EnumerateArray());
        Assert.Equal("O computador voltou a ficar online.", resolvido.GetProperty("resolucao").GetString());
        Assert.Equal("RESOLVIDO", resolvido.GetProperty("statusChamado").GetString());

        var historico = await (await admin.GetAsync($"/api/chamados/{chamadoId}/historico")).EsperarAsync(HttpStatusCode.OK);
        var ultimo = historico.EnumerateArray().Last();
        Assert.Equal("ALTERACAO_STATUS", ultimo.GetProperty("tipo").GetString());
        Assert.StartsWith("Alerta resolvido automaticamente: O computador voltou a ficar online.", ultimo.GetProperty("descricao").GetString());

        var auditoria = await (await admin.GetAsync($"/api/dispositivos/auditoria?dispositivoId={agente.DispositivoId}&tamanhoPagina=20"))
            .EsperarAsync(HttpStatusCode.OK);
        var acoes = auditoria.GetProperty("itens").EnumerateArray().Select(e => e.GetProperty("acao").GetString()).ToList();
        Assert.Contains("ALERTA_ABERTO", acoes);
        Assert.Contains("ALERTA_RESOLVIDO", acoes);
    }

    [Fact]
    public async Task Offline_respeita_a_duracao_e_o_tempo_desde_que_a_api_subiu()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        await UltimoContatoAsync(agente, TimeSpan.FromMinutes(8));
        await AvaliarAsync();
        Assert.Empty((await AlertasAsync(agente)).GetProperty("abertos").EnumerateArray());

        // Sem contato há 30 min, mas a API acabou de subir: os agentes ainda estão reconectando.
        await UltimoContatoAsync(agente, TimeSpan.FromMinutes(30));
        await AvaliarAsync(monitorandoDesde: DateTimeOffset.UtcNow.AddMinutes(-1));
        Assert.Empty((await AlertasAsync(agente)).GetProperty("abertos").EnumerateArray());
    }

    [Fact]
    public async Task Chamado_assumido_so_ganha_anotacao_e_a_volta_do_problema_entra_no_mesmo_chamado()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        await UltimoContatoAsync(agente, TimeSpan.FromMinutes(20));
        await AvaliarAsync();
        var chamadoId = (await AlertaAbertoAsync(agente, "OFFLINE")).GetProperty("chamadoId").GetInt32();
        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);
        await (await tecnico.PatchAsync($"/api/chamados/{chamadoId}/assumir", null)).EsperarAsync(HttpStatusCode.OK);

        var conexao = await agente.ConectarComTerminalAsync(liberado: false);
        await AvaliarAsync();

        var chamado = await (await tecnico.GetAsync($"/api/chamados/{chamadoId}")).EsperarAsync(HttpStatusCode.OK);
        Assert.Equal("ABERTO", chamado.GetProperty("status").GetString()); // um técnico cuida: o sistema não resolve
        var historico = await (await tecnico.GetAsync($"/api/chamados/{chamadoId}/historico")).EsperarAsync(HttpStatusCode.OK);
        Assert.Equal("COMENTARIO", historico.EnumerateArray().Last().GetProperty("tipo").GetString());

        await conexao.StopAsync();
        await EsperarOfflineAsync(agente);
        await UltimoContatoAsync(agente, TimeSpan.FromMinutes(20));
        await AvaliarAsync();

        var novo = await AlertaAbertoAsync(agente, "OFFLINE");
        Assert.Equal(chamadoId, novo.GetProperty("chamadoId").GetInt32());
        historico = await (await tecnico.GetAsync($"/api/chamados/{chamadoId}/historico")).EsperarAsync(HttpStatusCode.OK);
        Assert.StartsWith("O alerta disparou de novo:", historico.EnumerateArray().Last().GetProperty("descricao").GetString());
    }

    // ---------- Recursos ----------

    [Fact]
    public async Task Cpu_acima_do_limite_pelo_tempo_todo_abre_e_so_normaliza_com_o_mesmo_tempo_abaixo()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        await agente.ConectarComTerminalAsync(liberado: false);

        // Só 4 minutos de amostras: ainda não dá para afirmar "10 minutos acima".
        await AmostrasAsync(agente, minutos: 4, cpu: 97);
        await AvaliarAsync();
        Assert.Empty((await AlertasAsync(agente)).GetProperty("abertos").EnumerateArray());

        // Uma amostra abaixo no meio da janela também segura o alerta.
        await AmostrasAsync(agente, minutos: 10, cpu: 97, cpuNoMinuto5: 50);
        await AvaliarAsync();
        Assert.Empty((await AlertasAsync(agente)).GetProperty("abertos").EnumerateArray());

        await AmostrasAsync(agente, minutos: 10, cpu: 97, faltandoMinuto: 6);
        await AvaliarAsync();
        var alerta = await AlertaAbertoAsync(agente, "CPU");
        Assert.Equal("CPU acima de 90% há 10 minutos (entre 97% e 97% no período).", alerta.GetProperty("descricao").GetString());
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        var chamado = await (await admin.GetAsync($"/api/chamados/{alerta.GetProperty("chamadoId").GetInt32()}")).EsperarAsync(HttpStatusCode.OK);
        Assert.Equal("MEDIA", chamado.GetProperty("prioridade").GetString());

        // Voltou ao normal só agora: ainda há amostras altas na janela.
        await AmostrasAsync(agente, minutos: 10, cpu: 97, cpuNoMinuto5: 20);
        await AvaliarAsync();
        Assert.Single((await AlertasAsync(agente)).GetProperty("abertos").EnumerateArray());

        await AmostrasAsync(agente, minutos: 10, cpu: 35);
        await AvaliarAsync();
        var resolvido = Assert.Single((await AlertasAsync(agente)).GetProperty("resolvidos").EnumerateArray());
        Assert.Equal("CPU abaixo de 90% há 10 minutos (máximo de 35% no período).", resolvido.GetProperty("resolucao").GetString());
    }

    [Fact]
    public async Task Memoria_e_disco_usam_as_proprias_colunas_e_regra_desligada_resolve_o_alerta()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        await agente.ConectarComTerminalAsync(liberado: false);
        await AmostrasAsync(agente, minutos: 10, cpu: 10, memoria: 95.5, disco: 92.25);

        await AvaliarAsync();

        var abertos = (await AlertasAsync(agente)).GetProperty("abertos").EnumerateArray().ToList();
        Assert.Equal(["DISCO", "MEMORIA"], abertos.Select(a => a.GetProperty("tipo").GetString()).Order());
        Assert.Contains(abertos, a => a.GetProperty("descricao").GetString() == "Memória acima de 90% há 10 minutos (entre 95,5% e 95,5% no período).");
        Assert.Contains(abertos, a => a.GetProperty("descricao").GetString()!.StartsWith("Disco mais cheio acima de 90%"));

        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        try
        {
            await (await admin.PutAsJsonAsync("/api/alertas/regras/DISCO", new { ativa = false, limitePercentual = 90, duracaoMinutos = 10 }))
                .EsperarAsync(HttpStatusCode.OK);
            await AvaliarAsync();

            var alertas = await AlertasAsync(agente);
            Assert.Equal("MEMORIA", Assert.Single(alertas.GetProperty("abertos").EnumerateArray()).GetProperty("tipo").GetString());
            var resolvido = Assert.Single(alertas.GetProperty("resolvidos").EnumerateArray());
            Assert.Equal("A regra deste tipo de alerta foi desligada.", resolvido.GetProperty("resolucao").GetString());
        }
        finally
        {
            await RestaurarRegrasAsync();
        }
    }

    // ---------- Serviços ----------

    [Fact]
    public async Task Servico_monitorado_parado_abre_alerta_e_volta_a_rodar_resolve()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync(liberado: false);
        var estado = "PARADO";
        conexao.On<JsonElement>("ListarServicos", pedido => _ = conexao.InvokeAsync("ResponderServicos", new
        {
            pedidoId = pedido.GetProperty("pedidoId").GetGuid(),
            servicos = new[] { new { nome = "Spooler", nomeExibicao = "Spooler de Impressão", estado, inicializacao = "AUTOMATICA", podeParar = true } }
        }));
        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);
        var rota = $"/api/dispositivos/{agente.DispositivoId}/servicos-monitorados";

        var criado = await (await tecnico.PostAsJsonAsync(rota, new { nome = "spooler", nomeExibicao = "Spooler de Impressão" }))
            .EsperarAsync(HttpStatusCode.Created);
        await (await tecnico.PostAsJsonAsync(rota, new { nome = "SPOOLER" })).EsperarAsync(HttpStatusCode.Conflict);
        await (await tecnico.PostAsJsonAsync(rota, new { nome = "a\\b" })).EsperarAsync(HttpStatusCode.BadRequest);

        // 1ª leitura: parado desde agora; a regra pede 3 minutos.
        await AvaliarAsync();
        var lista = await (await tecnico.GetAsync(rota)).EsperarAsync(HttpStatusCode.OK);
        var monitorado = Assert.Single(lista.EnumerateArray());
        Assert.Equal("PARADO", monitorado.GetProperty("ultimoEstado").GetString());
        Assert.Equal(JsonValueKind.String, monitorado.GetProperty("paradoDesde").ValueKind);
        Assert.Empty((await AlertasAsync(agente)).GetProperty("abertos").EnumerateArray());

        await ComBancoAsync(banco => banco.ServicosMonitorados.Where(s => s.Id == criado.GetProperty("id").GetInt32())
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ParadoDesde, DateTimeOffset.UtcNow.AddMinutes(-5))));
        await AvaliarAsync();

        var alerta = await AlertaAbertoAsync(agente, "SERVICO");
        Assert.Equal("spooler", alerta.GetProperty("servico").GetString());
        Assert.StartsWith("O serviço \"Spooler de Impressão\" (spooler) está PARADO há 5 minutos", alerta.GetProperty("descricao").GetString());

        estado = "EM_EXECUCAO";
        await AvaliarAsync();
        var resolvido = Assert.Single((await AlertasAsync(agente)).GetProperty("resolvidos").EnumerateArray());
        Assert.Equal("O serviço \"Spooler de Impressão\" (spooler) voltou a rodar.", resolvido.GetProperty("resolucao").GetString());
        lista = await (await tecnico.GetAsync(rota)).EsperarAsync(HttpStatusCode.OK);
        Assert.Equal(JsonValueKind.Null, lista[0].GetProperty("paradoDesde").ValueKind);
    }

    [Fact]
    public async Task Servico_que_sumiu_alerta_e_deixar_de_monitorar_resolve()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync(liberado: false);
        conexao.On<JsonElement>("ListarServicos", pedido => _ = conexao.InvokeAsync("ResponderServicos", new
        {
            pedidoId = pedido.GetProperty("pedidoId").GetGuid(),
            servicos = Array.Empty<object>()
        }));
        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);
        var rota = $"/api/dispositivos/{agente.DispositivoId}/servicos-monitorados";
        var criado = await (await tecnico.PostAsJsonAsync(rota, new { nome = "AppDaEmpresa" })).EsperarAsync(HttpStatusCode.Created);
        var id = criado.GetProperty("id").GetInt32();
        await AvaliarAsync();
        await ComBancoAsync(banco => banco.ServicosMonitorados.Where(s => s.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ParadoDesde, DateTimeOffset.UtcNow.AddMinutes(-4))));
        await AvaliarAsync();
        Assert.Contains("não foi encontrado no computador", (await AlertaAbertoAsync(agente, "SERVICO")).GetProperty("descricao").GetString());

        await (await tecnico.DeleteAsync($"{rota}/{id}")).EsperarAsync(HttpStatusCode.NoContent);
        await (await tecnico.DeleteAsync($"{rota}/{id}")).EsperarAsync(HttpStatusCode.NotFound);
        await AvaliarAsync();

        var resolvido = Assert.Single((await AlertasAsync(agente)).GetProperty("resolvidos").EnumerateArray());
        Assert.Equal("O serviço deixou de ser monitorado.", resolvido.GetProperty("resolucao").GetString());
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        var auditoria = await (await admin.GetAsync($"/api/dispositivos/auditoria?dispositivoId={agente.DispositivoId}&tamanhoPagina=20"))
            .EsperarAsync(HttpStatusCode.OK);
        var acoes = auditoria.GetProperty("itens").EnumerateArray().Select(e => e.GetProperty("acao").GetString()).ToList();
        Assert.Contains("SERVICO_MONITORADO_ADICIONADO", acoes);
        Assert.Contains("SERVICO_MONITORADO_REMOVIDO", acoes);
    }

    [Fact]
    public async Task Limite_de_servicos_e_acesso_so_da_equipe()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);
        var usuario = await api.ClienteComoAsync(ApiFactory.Usuario);
        var rota = $"/api/dispositivos/{agente.DispositivoId}/servicos-monitorados";

        for (var i = 0; i < LimitesAlertas.MaximoServicosPorDispositivo; i++)
        {
            await (await tecnico.PostAsJsonAsync(rota, new { nome = $"Servico{i}" })).EsperarAsync(HttpStatusCode.Created);
        }

        await (await tecnico.PostAsJsonAsync(rota, new { nome = "UmAMais" })).EsperarAsync(HttpStatusCode.BadRequest);
        await (await tecnico.GetAsync($"/api/dispositivos/{Guid.NewGuid()}/servicos-monitorados")).EsperarAsync(HttpStatusCode.NotFound);
        await (await tecnico.GetAsync($"/api/alertas?dispositivoId={Guid.NewGuid()}")).EsperarAsync(HttpStatusCode.NotFound);
        Assert.Equal(HttpStatusCode.Forbidden, (await usuario.GetAsync(rota)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await usuario.GetAsync("/api/alertas")).StatusCode);
    }

    // ---------- Revogação e conta de sistema ----------

    [Fact]
    public async Task Dispositivo_revogado_resolve_os_alertas_e_a_conta_de_sistema_fica_escondida()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        await UltimoContatoAsync(agente, TimeSpan.FromMinutes(15));
        await AvaliarAsync();
        await AlertaAbertoAsync(agente, "OFFLINE");

        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        await (await admin.DeleteAsync($"/api/dispositivos/{agente.DispositivoId}")).EsperarAsync(HttpStatusCode.NoContent);
        await AvaliarAsync();
        var resolvido = Assert.Single((await AlertasAsync(agente)).GetProperty("resolvidos").EnumerateArray());
        Assert.Equal("O computador foi revogado.", resolvido.GetProperty("resolucao").GetString());

        var sistemaId = await ComBancoAsync(banco => banco.Usuarios.Where(u => u.Sistema).Select(u => u.Id).SingleAsync());
        var usuarios = await (await admin.GetAsync("/api/usuarios?tamanhoPagina=50&busca=monitoramento")).EsperarAsync(HttpStatusCode.OK);
        Assert.Empty(usuarios.GetProperty("itens").EnumerateArray());
        await (await admin.GetAsync($"/api/usuarios/{sistemaId}")).EsperarAsync(HttpStatusCode.NotFound);
        await (await admin.DeleteAsync($"/api/usuarios/{sistemaId}")).EsperarAsync(HttpStatusCode.NotFound);
        var login = await api.CreateClient().PostAsJsonAsync("/api/auth/login", new { email = LimitesAlertas.EmailUsuarioSistema, senha = "qualquer" });
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
    }

    // ---------- Apoio ----------

    private async Task AvaliarAsync(DateTimeOffset? monitorandoDesde = null)
    {
        await using var escopo = api.Services.CreateAsyncScope();
        await escopo.ServiceProvider.GetRequiredService<IAvaliacaoAlertas>()
            .AvaliarAsync(monitorandoDesde ?? DateTimeOffset.MinValue, TestContext.Current.CancellationToken);
    }

    private async Task<T> ComBancoAsync<T>(Func<AppDbContext, Task<T>> acao)
    {
        await using var escopo = api.Services.CreateAsyncScope();
        return await acao(escopo.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private Task UltimoContatoAsync(AgenteDeTeste agente, TimeSpan atras) =>
        ComBancoAsync(banco => banco.Dispositivos.Where(d => d.Id == agente.DispositivoId)
            .ExecuteUpdateAsync(d => d.SetProperty(x => x.UltimoContatoEm, DateTimeOffset.UtcNow - atras - TimeSpan.FromSeconds(20))));

    /// <summary>Troca as amostras do dispositivo por uma a cada minuto nos últimos <paramref name="minutos"/>.</summary>
    private Task AmostrasAsync(
        AgenteDeTeste agente, int minutos, double cpu, double memoria = 40, double? disco = 50, double? cpuNoMinuto5 = null,
        int? faltandoMinuto = null) =>
        ComBancoAsync(async banco =>
        {
            await banco.AmostrasMetricas.Where(a => a.DispositivoId == agente.DispositivoId).ExecuteDeleteAsync();
            var agora = DateTimeOffset.UtcNow;
            banco.AmostrasMetricas.AddRange(Enumerable.Range(0, minutos)
                .Where(i => i != faltandoMinuto)
                .Select(i => new AmostraMetrica
                {
                    DispositivoId = agente.DispositivoId,
                    ColetadaEm = agora.AddMinutes(-i).AddSeconds(-10),
                    CpuPercentual = i == 5 && cpuNoMinuto5 is { } outro ? outro : cpu,
                    MemoriaPercentual = memoria,
                    DiscoPercentual = disco,
                    DiscoUnidade = disco is null ? null : "C:"
                }));
            return await banco.SaveChangesAsync();
        });

    private async Task<JsonElement> AlertasAsync(AgenteDeTeste agente)
    {
        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);
        return await (await tecnico.GetAsync($"/api/alertas?dispositivoId={agente.DispositivoId}")).EsperarAsync(HttpStatusCode.OK);
    }

    private async Task<JsonElement> AlertaAbertoAsync(AgenteDeTeste agente, string tipo)
    {
        var abertos = (await AlertasAsync(agente)).GetProperty("abertos").EnumerateArray().ToList();
        var alerta = Assert.Single(abertos, a => a.GetProperty("tipo").GetString() == tipo);
        Assert.Equal(agente.Hostname, alerta.GetProperty("hostname").GetString());
        Assert.Equal(JsonValueKind.Number, alerta.GetProperty("chamadoId").ValueKind);
        return alerta;
    }

    private async Task EsperarOfflineAsync(AgenteDeTeste agente)
    {
        for (var i = 0; i < 50 && (await agente.ObterComoEquipeAsync()).GetProperty("online").GetBoolean(); i++)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }
    }

    private Task RestaurarRegrasAsync() =>
        ComBancoAsync(async banco =>
        {
            foreach (var regra in await banco.RegrasAlerta.ToListAsync())
            {
                regra.Ativa = true;
                regra.LimitePercentual = RegraAlerta.TemLimite(regra.Tipo) ? 90 : null;
                regra.DuracaoMinutos = regra.Tipo == Models.Enums.TipoAlerta.Servico ? 3 : 10;
            }

            return await banco.SaveChangesAsync();
        });
}
