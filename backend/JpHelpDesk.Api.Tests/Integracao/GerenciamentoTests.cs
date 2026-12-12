using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JpHelpDesk.Api.Exceptions;
using JpHelpDesk.Api.Services.Agentes;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace JpHelpDesk.Api.Tests.Integracao;

/// <summary>
/// Remote Management, Fase 5 (parte 5a): processos e serviços. Listas só de leitura para a equipe; ações com a
/// permissão "Gerenciamento remoto" e a trava local da máquina; pedido e resposta ligados por ID e aceitos só do
/// dispositivo certo; auditoria com técnico, motivo e resultado. O agente aqui é o <see cref="AgenteDeTeste"/>
/// (protocolo do hub à mão); o ciclo com o runtime real do agente está em AgenteRealTests.
/// </summary>
public class GerenciamentoTests(ApiFactory api)
{
    // ---------- Listas ----------

    [Fact]
    public async Task Equipe_ve_os_processos_lidos_do_agente()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync(liberado: false);
        conexao.On<JsonElement>("ListarProcessos", pedido => _ = conexao.InvokeAsync("ResponderProcessos", new
        {
            pedidoId = pedido.GetProperty("pedidoId").GetGuid(),
            processos = new[]
            {
                new { pid = 1234, nome = "notepad.exe", sessaoId = 1, usuario = "PC\\ana", memoriaBytes = 20_000_000L, cpuPercentual = 3.5, iniciadoEm = "2026-12-12T10:00:00Z" }
            }
        }));
        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);

        var lista = await (await tecnico.GetAsync(Rota(agente, "processos"))).EsperarAsync(HttpStatusCode.OK);

        var processo = Assert.Single(lista.GetProperty("processos").EnumerateArray());
        Assert.Equal(1234, processo.GetProperty("pid").GetInt32());
        Assert.Equal("notepad.exe", processo.GetProperty("nome").GetString());
        Assert.Equal("PC\\ana", processo.GetProperty("usuario").GetString());
        Assert.Equal(3.5, processo.GetProperty("cpuPercentual").GetDouble());
        Assert.Equal(JsonValueKind.String, lista.GetProperty("lidaEm").ValueKind);
    }

    [Fact]
    public async Task Equipe_ve_os_servicos_e_o_erro_do_agente_vira_409()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync(liberado: false);
        var chamadas = 0;
        conexao.On<JsonElement>("ListarServicos", pedido =>
        {
            var pedidoId = pedido.GetProperty("pedidoId").GetGuid();
            _ = Interlocked.Increment(ref chamadas) == 1
                ? conexao.InvokeAsync("ResponderServicos", new
                {
                    pedidoId,
                    servicos = new[] { new { nome = "Spooler", nomeExibicao = "Spooler de Impressão", estado = "EM_EXECUCAO", inicializacao = "AUTOMATICA", podeParar = true } }
                })
                : conexao.InvokeAsync("ResponderServicos", new { pedidoId, servicos = Array.Empty<object>(), erro = "SCM indisponível" });
        });
        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);

        var lista = await (await tecnico.GetAsync(Rota(agente, "servicos"))).EsperarAsync(HttpStatusCode.OK);
        var erro = await (await tecnico.GetAsync(Rota(agente, "servicos"))).EsperarAsync(HttpStatusCode.Conflict);

        var servico = Assert.Single(lista.GetProperty("servicos").EnumerateArray());
        Assert.Equal("Spooler", servico.GetProperty("nome").GetString());
        Assert.Equal("EM_EXECUCAO", servico.GetProperty("estado").GetString());
        Assert.Contains("SCM indisponível", erro.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Lista_offline_dispositivo_inexistente_e_perfil_usuario()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);
        var usuario = await api.ClienteComoAsync(ApiFactory.Usuario);

        await (await tecnico.GetAsync(Rota(agente, "processos"))).EsperarAsync(HttpStatusCode.Conflict);
        await (await tecnico.GetAsync($"/api/dispositivos/{Guid.NewGuid()}/servicos")).EsperarAsync(HttpStatusCode.NotFound);
        Assert.Equal(HttpStatusCode.Forbidden, (await usuario.GetAsync(Rota(agente, "processos"))).StatusCode);
    }

    [Fact]
    public async Task Hub_recusa_lista_com_dados_invalidos()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync(liberado: false);

        var demais = Enumerable.Range(1, 2001).Select(i => new { pid = i, nome = "x.exe", sessaoId = 0, memoriaBytes = 1L, cpuPercentual = 0.0 });
        await Assert.ThrowsAsync<HubException>(() => conexao.InvokeAsync("ResponderProcessos", new { pedidoId = Guid.NewGuid(), processos = demais }));
        await Assert.ThrowsAsync<HubException>(() => conexao.InvokeAsync("ResponderServicos", new
        {
            pedidoId = Guid.NewGuid(),
            servicos = new[] { new { nome = "X", nomeExibicao = "X", estado = "EXPLODINDO", inicializacao = "MANUAL", podeParar = true } }
        }));
    }

    // ---------- Ações ----------

    [Fact]
    public async Task Tecnico_autorizado_reinicia_servico_e_a_auditoria_guarda_motivo_e_resultado()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync(liberado: false, gerenciamentoRemoto: true);
        var recebida = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        conexao.On<JsonElement>("ExecutarAcaoGerenciamento", acao =>
        {
            recebida.TrySetResult(acao);
            _ = conexao.InvokeAsync("ResponderAcaoGerenciamento", new
            {
                pedidoId = acao.GetProperty("pedidoId").GetGuid(),
                sucesso = true,
                mensagem = "\"Spooler de Impressão\" reiniciado.",
                estadoServico = "EM_EXECUCAO"
            });
        });
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var resultado = await (await tecnico.PostAsJsonAsync(Rota(agente, "servicos/Spooler/acoes"),
            new { acao = "REINICIAR", motivo = "Chamado #42: fila de impressão travada" })).EsperarAsync(HttpStatusCode.OK);

        Assert.True(resultado.GetProperty("sucesso").GetBoolean());
        Assert.Equal("EM_EXECUCAO", resultado.GetProperty("estadoServico").GetString());
        var acao = await recebida.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("REINICIAR_SERVICO", acao.GetProperty("acao").GetString());
        Assert.Equal("Spooler", acao.GetProperty("servico").GetString());

        var auditoria = await AuditoriaAsync(agente);
        Assert.Contains(auditoria, e => e.GetProperty("acao").GetString() == "SERVICO_REINICIADO"
            && e.GetProperty("detalhes").GetString()!.Contains("fila de impressão travada")
            && e.GetProperty("detalhes").GetString()!.Contains("reiniciado"));
    }

    [Fact]
    public async Task Encerrar_processo_manda_nome_e_inicio_e_recusa_do_agente_vira_falha_auditada()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync(liberado: false, gerenciamentoRemoto: true);
        var recebida = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        conexao.On<JsonElement>("ExecutarAcaoGerenciamento", acao =>
        {
            recebida.TrySetResult(acao);
            _ = conexao.InvokeAsync("ResponderAcaoGerenciamento", new
            {
                pedidoId = acao.GetProperty("pedidoId").GetGuid(),
                sucesso = false,
                mensagem = "O processo 1234 agora é outro programa. Atualize a lista."
            });
        });
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var resultado = await (await tecnico.PostAsJsonAsync(Rota(agente, "processos/1234/encerramento"),
            new { nome = "notepad.exe", iniciadoEm = "2026-12-12T10:00:00Z", motivo = "Programa travado" })).EsperarAsync(HttpStatusCode.OK);

        Assert.False(resultado.GetProperty("sucesso").GetBoolean());
        var acao = await recebida.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("ENCERRAR_PROCESSO", acao.GetProperty("acao").GetString());
        Assert.Equal(1234, acao.GetProperty("pid").GetInt32());
        Assert.Equal("notepad.exe", acao.GetProperty("nomeProcesso").GetString());
        Assert.Equal(DateTimeOffset.Parse("2026-12-12T10:00:00Z"), acao.GetProperty("iniciadoEm").GetDateTimeOffset());
        Assert.Contains(await AuditoriaAsync(agente), e => e.GetProperty("acao").GetString() == "ACAO_GERENCIAMENTO_FALHOU"
            && e.GetProperty("detalhes").GetString()!.Contains("outro programa"));
    }

    [Fact]
    public async Task Sem_a_permissao_nao_age_e_a_tentativa_fica_na_auditoria()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync(liberado: true, gerenciamentoRemoto: true);
        var recebeu = false;
        conexao.On<JsonElement>("ExecutarAcaoGerenciamento", _ => recebeu = true);
        var (tecnico, _) = await UsuarioAsync("TECNICO");

        var resposta = await tecnico.PostAsJsonAsync(Rota(agente, "servicos/Spooler/acoes"), new { acao = "PARAR", motivo = "Teste sem permissão" });

        Assert.Equal(HttpStatusCode.Forbidden, resposta.StatusCode);
        Assert.False(recebeu);
        Assert.Contains(await AuditoriaAsync(agente), e => e.GetProperty("acao").GetString() == "GERENCIAMENTO_NEGADO");
    }

    [Fact]
    public async Task Com_a_trava_da_maquina_bloqueada_a_acao_e_recusada()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        await agente.ConectarComTerminalAsync(liberado: true, gerenciamentoRemoto: false);
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var erro = await (await tecnico.PostAsJsonAsync(Rota(agente, "servicos/Spooler/acoes"),
            new { acao = "PARAR", motivo = "Fila travada" })).EsperarAsync(HttpStatusCode.BadRequest);

        Assert.Contains("GERENCIAMENTO_REMOTO=1", erro.GetProperty("detail").GetString());
        Assert.False((await agente.ObterComoEquipeAsync()).GetProperty("gerenciamentoRemotoHabilitado").GetBoolean());
    }

    [Theory]
    [InlineData("servicos/Spooler/acoes", """{ "acao": "FORMATAR", "motivo": "Teste inválido" }""")]
    [InlineData("servicos/Spooler/acoes", """{ "acao": "PARAR", "motivo": "x" }""")]
    [InlineData("servicos/..%5CSpooler/acoes", """{ "acao": "PARAR", "motivo": "Nome com barra" }""")]
    [InlineData("processos/0/encerramento", """{ "nome": "notepad.exe", "motivo": "PID zero" }""")]
    [InlineData("processos/10/encerramento", """{ "nome": "", "motivo": "Sem nome" }""")]
    public async Task Pedidos_invalidos_sao_recusados_antes_do_agente(string caminho, string corpo)
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync(liberado: false, gerenciamentoRemoto: true);
        var recebeu = false;
        conexao.On<JsonElement>("ExecutarAcaoGerenciamento", _ => recebeu = true);
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var resposta = await tecnico.PostAsync(Rota(agente, caminho), new StringContent(corpo, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        Assert.False(recebeu);
    }

    [Fact]
    public async Task Resposta_de_outro_dispositivo_e_ignorada()
    {
        await using var alvo = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        await using var intruso = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexaoAlvo = await alvo.ConectarComTerminalAsync(liberado: false, gerenciamentoRemoto: true);
        var conexaoIntruso = await intruso.ConectarComTerminalAsync(liberado: false);
        var pedido = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        conexaoAlvo.On<JsonElement>("ExecutarAcaoGerenciamento", acao => pedido.TrySetResult(acao.GetProperty("pedidoId").GetGuid()));
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var requisicao = tecnico.PostAsJsonAsync(Rota(alvo, "servicos/Spooler/acoes"), new { acao = "PARAR", motivo = "Fila travada" });
        var pedidoId = await pedido.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Outro computador tenta responder pelo alvo: ignorado; a resposta que vale é a do próprio alvo.
        await conexaoIntruso.InvokeAsync("ResponderAcaoGerenciamento", new { pedidoId, sucesso = true, mensagem = "Forjado." });
        await conexaoAlvo.InvokeAsync("ResponderAcaoGerenciamento", new { pedidoId, sucesso = true, mensagem = "\"Spooler\" parado.", estadoServico = "PARADO" });

        var resultado = await (await requisicao).EsperarAsync(HttpStatusCode.OK);
        Assert.Equal("\"Spooler\" parado.", resultado.GetProperty("mensagem").GetString());
    }

    [Fact]
    public async Task Agente_que_cai_antes_de_responder_vira_409_auditado()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync(liberado: false, gerenciamentoRemoto: true);
        conexao.On<JsonElement>("ExecutarAcaoGerenciamento", _ => { conexao.StopAsync(); });
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var erro = await (await tecnico.PostAsJsonAsync(Rota(agente, "servicos/Spooler/acoes"),
            new { acao = "PARAR", motivo = "Fila travada" })).EsperarAsync(HttpStatusCode.Conflict);

        Assert.Contains("desconectou", erro.GetProperty("detail").GetString());
        Assert.Contains(await AuditoriaAsync(agente), e => e.GetProperty("acao").GetString() == "ACAO_GERENCIAMENTO_FALHOU"
            && e.GetProperty("detalhes").GetString()!.Contains("desconectou"));
    }

    // ---------- Permissão ----------

    [Fact]
    public async Task Admin_concede_e_retira_a_permissao_com_auditoria_e_usuario_comum_nao_recebe()
    {
        var (tecnicoId, tecnicoEmail) = await api.CriarUsuarioAsync("TECNICO");
        var (_, usuarioId) = await UsuarioAsync("USUARIO");
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);

        var concedida = await (await admin.PutAsJsonAsync($"/api/usuarios/{tecnicoId}/gerenciamento-remoto", new { permitido = true }))
            .EsperarAsync(HttpStatusCode.OK);
        var retirada = await (await admin.PutAsJsonAsync($"/api/usuarios/{tecnicoId}/gerenciamento-remoto", new { permitido = false }))
            .EsperarAsync(HttpStatusCode.OK);
        var recusada = await admin.PutAsJsonAsync($"/api/usuarios/{usuarioId}/gerenciamento-remoto", new { permitido = true });
        var tecnicoTentando = await (await api.ClienteComoAsync(ApiFactory.Tecnico))
            .PutAsJsonAsync($"/api/usuarios/{tecnicoId}/gerenciamento-remoto", new { permitido = true });

        Assert.True(concedida.GetProperty("gerenciamentoRemoto").GetBoolean());
        Assert.False(retirada.GetProperty("gerenciamentoRemoto").GetBoolean());
        Assert.False(retirada.GetProperty("terminalRemoto").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, recusada.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, tecnicoTentando.StatusCode);

        var corpo = await admin.GetFromJsonAsync<JsonElement>("/api/dispositivos/auditoria?tamanhoPagina=50");
        var acoes = corpo.GetProperty("itens").EnumerateArray()
            .Where(e => e.GetProperty("detalhes").GetString()!.Contains(tecnicoEmail))
            .Select(e => e.GetProperty("acao").GetString())
            .ToList();
        Assert.Contains("PERMISSAO_GERENCIAMENTO_CONCEDIDA", acoes);
        Assert.Contains("PERMISSAO_GERENCIAMENTO_REVOGADA", acoes);
    }

    // ---------- Pedidos pendentes (unidade) ----------

    [Fact]
    public async Task Pedido_sem_resposta_estoura_o_tempo_e_e_limpo()
    {
        var pedidos = new PedidosAgente();
        var dispositivo = Guid.NewGuid();
        var id = pedidos.Abrir<string>(dispositivo, "c1");

        await Assert.ThrowsAsync<SemRespostaDoAgenteException>(() => pedidos.EsperarAsync<string>(id, TimeSpan.FromMilliseconds(50), CancellationToken.None));

        Assert.Equal(0, pedidos.Abertos);
        Assert.False(pedidos.Responder(dispositivo, id, "tarde"));
    }

    [Fact]
    public void Pedido_so_aceita_resposta_do_mesmo_dispositivo_e_tipo_e_tem_limite()
    {
        var pedidos = new PedidosAgente();
        var dispositivo = Guid.NewGuid();
        var id = pedidos.Abrir<string>(dispositivo, "c1");

        Assert.False(pedidos.Responder(Guid.NewGuid(), id, "outro dispositivo"));
        Assert.False(pedidos.Responder(dispositivo, id, new object()));
        Assert.True(pedidos.Responder(dispositivo, id, "certo"));
        Assert.False(pedidos.Responder(dispositivo, id, "de novo"));

        for (var i = 1; i < PedidosAgente.MaximoPorDispositivo; i++)
        {
            pedidos.Abrir<string>(dispositivo, "c1");
        }

        Assert.Throws<ConflitoException>(() => pedidos.Abrir<string>(dispositivo, "c1"));
        pedidos.Abrir<string>(Guid.NewGuid(), "c2"); // outro dispositivo não é afetado
    }

    [Fact]
    public async Task Queda_da_conexao_falha_so_os_pedidos_dela()
    {
        var pedidos = new PedidosAgente();
        var dispositivo = Guid.NewGuid();
        var daConexaoQueCaiu = pedidos.Abrir<string>(dispositivo, "c1");
        var daNova = pedidos.Abrir<string>(dispositivo, "c2");
        var espera1 = pedidos.EsperarAsync<string>(daConexaoQueCaiu, TimeSpan.FromSeconds(5), CancellationToken.None);
        var espera2 = pedidos.EsperarAsync<string>(daNova, TimeSpan.FromSeconds(5), CancellationToken.None);

        pedidos.FalharDaConexao("c1");
        pedidos.Responder(dispositivo, daNova, "ok");

        await Assert.ThrowsAsync<ConflitoException>(() => espera1);
        Assert.Equal("ok", await espera2);
    }

    // ---------- Apoio ----------

    private static string Rota(AgenteDeTeste agente, string caminho) => $"/api/dispositivos/{agente.DispositivoId}/{caminho}";

    private async Task<List<JsonElement>> AuditoriaAsync(AgenteDeTeste agente)
    {
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        var corpo = await admin.GetFromJsonAsync<JsonElement>($"/api/dispositivos/auditoria?dispositivoId={agente.DispositivoId}&tamanhoPagina=50");
        return [.. corpo.GetProperty("itens").EnumerateArray()];
    }

    /// <summary>Usuário novo a cada teste: a permissão é estado global, e os usuários do seed são compartilhados.</summary>
    private async Task<(HttpClient Cliente, int Id)> UsuarioAsync(string perfil)
    {
        var (id, email) = await api.CriarUsuarioAsync(perfil);
        return (await api.ClienteComoAsync(email), id);
    }

    private async Task<(HttpClient Cliente, int Id)> TecnicoComPermissaoAsync()
    {
        var (cliente, id) = await UsuarioAsync("TECNICO");
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        await (await admin.PutAsJsonAsync($"/api/usuarios/{id}/gerenciamento-remoto", new { permitido = true })).EsperarAsync(HttpStatusCode.OK);
        return (cliente, id);
    }
}
