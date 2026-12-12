using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JpHelpDesk.Api.Services.Agentes;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Options;

namespace JpHelpDesk.Api.Tests.Integracao;

/// <summary>
/// Remote Management, Fase 4: acesso remoto assistido. Sinalização WebRTC entre o navegador do técnico (hub
/// /hubs/acesso-remoto, token na query) e o agente (hub /hubs/agentes, simulado com <see cref="AgenteDeTeste"/>),
/// estados da sessão, uma por vez, quedas e auditoria. O ciclo com o AgenteRuntime real está em AgenteRealTests.
/// </summary>
public class AcessoRemotoTests(ApiFactory api)
{
    /// <summary>Agente conectado que guarda tudo o que o servidor mandar sobre sessões.</summary>
    private sealed class AgenteEscutando
    {
        public required AgenteDeTeste Agente { get; init; }
        public required HubConnection Conexao { get; init; }
        public ConcurrentQueue<JsonElement> Pedidos { get; } = new();
        public ConcurrentQueue<JsonElement> Sinais { get; } = new();
        public ConcurrentQueue<Guid> Encerramentos { get; } = new();

        public Task AtualizarAsync(Guid sessaoId, string status, string? mensagem = null, bool controleRetirado = false) =>
            Conexao.InvokeAsync("AtualizarSessaoRemota", new { sessaoId, status, mensagem, usuarioLocal = @"EMPRESA\joao", controleRetirado });

        public Task SinalAsync(Guid sessaoId, string tipo, string? sdp = null, string? candidato = null) =>
            Conexao.InvokeAsync("EnviarSinalSessaoRemota", new { sessaoId, tipo, sdp, candidato, sdpMid = "0", sdpMLineIndex = 0 });
    }

    private async Task<AgenteEscutando> AgenteAsync(object[]? sessoes = null)
    {
        var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync(liberado: false, sessoes: sessoes);
        var escutando = new AgenteEscutando { Agente = agente, Conexao = conexao };
        conexao.On<JsonElement>("IniciarSessaoRemota", p => escutando.Pedidos.Enqueue(p));
        conexao.On<JsonElement>("SinalSessaoRemota", s => escutando.Sinais.Enqueue(s));
        conexao.On<Guid>("EncerrarSessaoRemota", id => escutando.Encerramentos.Enqueue(id));

        // O servidor só considera online depois do OnConnectedAsync (o StartAsync volta antes).
        await Esperar.AteAsync(async () => (await agente.ObterComoEquipeAsync()).GetProperty("online").GetBoolean());
        return escutando;
    }

    private Task<TecnicoAcessoRemoto> TecnicoAsync(string? email = null) =>
        TecnicoAcessoRemoto.ConectarAsync(api, email ?? ApiFactory.Tecnico);

    private static Guid Id(JsonElement iniciada) => iniciada.GetProperty("sessao").GetProperty("id").GetGuid();

    // ---------- Fluxo completo ----------

    [Fact]
    public async Task Sessao_aceita_troca_sinais_fica_ativa_e_o_tecnico_encerra_com_tudo_registrado()
    {
        var a = await AgenteAsync();
        await using var _ = a.Agente;
        await using var tecnico = await TecnicoAsync();

        var iniciada = await tecnico.IniciarAsync(a.Agente.DispositivoId);
        var sessaoId = Id(iniciada);
        Assert.Equal("SOLICITADA", iniciada.GetProperty("sessao").GetProperty("status").GetString());
        Assert.Equal("ASSISTIDO", iniciada.GetProperty("sessao").GetProperty("modo").GetString());
        Assert.Equal(0, iniciada.GetProperty("servidoresIce").GetArrayLength()); // sem STUN/TURN configurado nos testes

        // O agente recebe quem pediu e o motivo (para mostrar ao usuário).
        await Esperar.AteAsync(() => Task.FromResult(!a.Pedidos.IsEmpty));
        var pedido = a.Pedidos.Single();
        Assert.Equal(sessaoId, pedido.GetProperty("sessaoId").GetGuid());
        Assert.Equal("Técnico de Suporte", pedido.GetProperty("nomeTecnico").GetString());
        Assert.Equal("Chamado #7: tela azul", pedido.GetProperty("motivo").GetString());

        await a.AtualizarAsync(sessaoId, "AGUARDANDO_ACEITE");
        Assert.Equal(@"EMPRESA\joao", (await tecnico.EsperarStatusAsync("AGUARDANDO_ACEITE")).GetProperty("usuarioLocal").GetString());

        await a.AtualizarAsync(sessaoId, "CONECTANDO");
        Assert.NotEqual(JsonValueKind.Null, (await tecnico.EsperarStatusAsync("CONECTANDO")).GetProperty("aceitaEm").ValueKind);

        // Sinalização nos dois sentidos, só entre os donos da sessão.
        await a.SinalAsync(sessaoId, "offer", sdp: "v=0 oferta");
        await a.SinalAsync(sessaoId, "candidate", candidato: "candidate:1 1 udp 2122260223 10.0.0.5 50000 typ host");
        await Esperar.AteAsync(() => Task.FromResult(tecnico.Sinais.Count == 2));
        Assert.Equal("v=0 oferta", tecnico.Sinais.First().GetProperty("sdp").GetString());

        await tecnico.Conexao.InvokeAsync("EnviarSinal", new { sessaoId, tipo = "answer", sdp = "v=0 resposta" });
        await tecnico.Conexao.InvokeAsync("EnviarSinal", new { sessaoId, tipo = "candidate", candidato = "candidate:2 1 udp 1 10.0.0.9 6000 typ host", sdpMid = "0", sdpMLineIndex = 0 });
        await Esperar.AteAsync(() => Task.FromResult(a.Sinais.Count == 2));
        Assert.Equal("answer", a.Sinais.First().GetProperty("tipo").GetString());
        Assert.Equal("v=0 resposta", a.Sinais.First().GetProperty("sdp").GetString());
        Assert.Equal("0", a.Sinais.Last().GetProperty("sdpMid").GetString());

        await a.AtualizarAsync(sessaoId, "ATIVA");
        await tecnico.EsperarStatusAsync("ATIVA");

        await tecnico.Conexao.InvokeAsync("EncerrarSessao", sessaoId);
        var encerrada = await tecnico.EsperarStatusAsync("ENCERRADA");
        Assert.Equal("Técnico de Suporte", encerrada.GetProperty("encerradaPor").GetProperty("nome").GetString());
        await Esperar.AteAsync(() => Task.FromResult(a.Encerramentos.Contains(sessaoId)));

        // Aviso atrasado do agente não reabre a sessão.
        await a.AtualizarAsync(sessaoId, "ATIVA");

        var historico = await Historico(a.Agente);
        var registro = historico.Single(s => s.GetProperty("id").GetGuid() == sessaoId);
        Assert.Equal("ENCERRADA", registro.GetProperty("status").GetString());
        Assert.Equal(@"EMPRESA\joao", registro.GetProperty("usuarioLocal").GetString());
        Assert.NotEqual(JsonValueKind.Null, registro.GetProperty("iniciadaEm").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, registro.GetProperty("encerradaEm").ValueKind);

        var acoes = (await AuditoriaAsync(a.Agente)).Select(e => e.GetProperty("acao").GetString()).ToList();
        Assert.Contains("SESSAO_REMOTA_SOLICITADA", acoes);
        Assert.Contains("SESSAO_REMOTA_ACEITA", acoes);
        Assert.Contains("SESSAO_REMOTA_ENCERRADA", acoes);
    }

    [Fact]
    public async Task Usuario_que_nega_recusa_a_sessao_e_a_recusa_fica_na_auditoria()
    {
        var a = await AgenteAsync();
        await using var _ = a.Agente;
        await using var tecnico = await TecnicoAsync();
        var sessaoId = Id(await tecnico.IniciarAsync(a.Agente.DispositivoId));

        await a.AtualizarAsync(sessaoId, "AGUARDANDO_ACEITE");
        await a.AtualizarAsync(sessaoId, "RECUSADA", @"EMPRESA\joao negou o acesso.");

        var recusada = await tecnico.EsperarStatusAsync("RECUSADA");
        Assert.Equal(@"EMPRESA\joao negou o acesso.", recusada.GetProperty("mensagem").GetString());
        Assert.Contains(await AuditoriaAsync(a.Agente), e => e.GetProperty("acao").GetString() == "SESSAO_REMOTA_RECUSADA");

        // O computador fica livre para um novo pedido.
        Assert.NotEqual(sessaoId, Id(await tecnico.IniciarAsync(a.Agente.DispositivoId)));
    }

    // ---------- Controle (mouse e teclado) ----------

    private static string Detalhes(List<JsonElement> auditoria, string acao) =>
        auditoria.First(e => e.GetProperty("acao").GetString() == acao).GetProperty("detalhes").GetString()!;

    [Fact]
    public async Task Pedido_sem_controle_e_so_ver_para_o_agente_e_na_auditoria()
    {
        var a = await AgenteAsync();
        await using var _ = a.Agente;
        await using var tecnico = await TecnicoAsync();

        var iniciada = await tecnico.IniciarAsync(a.Agente.DispositivoId);
        Assert.False(iniciada.GetProperty("sessao").GetProperty("controle").GetBoolean());
        await Esperar.AteAsync(() => Task.FromResult(!a.Pedidos.IsEmpty));
        Assert.False(a.Pedidos.Single().GetProperty("controle").GetBoolean());

        Assert.Contains("só ver", Detalhes(await AuditoriaAsync(a.Agente), "SESSAO_REMOTA_SOLICITADA"));
    }

    [Fact]
    public async Task Pedido_com_controle_chega_ao_agente_e_o_so_ver_do_usuario_fica_registrado_uma_vez()
    {
        var a = await AgenteAsync();
        await using var _ = a.Agente;
        await using var tecnico = await TecnicoAsync();

        var iniciada = await tecnico.IniciarAsync(a.Agente.DispositivoId, controle: true);
        var sessaoId = Id(iniciada);
        Assert.True(iniciada.GetProperty("sessao").GetProperty("controle").GetBoolean());
        Assert.Equal(JsonValueKind.Null, iniciada.GetProperty("sessao").GetProperty("controleRetiradoEm").ValueKind);
        await Esperar.AteAsync(() => Task.FromResult(!a.Pedidos.IsEmpty));
        Assert.True(a.Pedidos.Single().GetProperty("controle").GetBoolean());

        // "Só ver" antes de a sessão estar ativa é ignorado (e não pula etapas).
        await a.AtualizarAsync(sessaoId, "CONECTANDO");
        await tecnico.EsperarStatusAsync("CONECTANDO");
        await a.AtualizarAsync(sessaoId, "ATIVA", controleRetirado: true);
        await a.AtualizarAsync(sessaoId, "ATIVA");
        var ativa = await tecnico.EsperarStatusAsync("ATIVA");
        Assert.Equal(JsonValueKind.Null, ativa.GetProperty("controleRetiradoEm").ValueKind);

        var antes = tecnico.Atualizacoes.Count;
        await a.AtualizarAsync(sessaoId, "ATIVA", @"EMPRESA\joao tirou o controle.", controleRetirado: true);
        await Esperar.AteAsync(() => Task.FromResult(tecnico.Atualizacoes.Count > antes));
        var retirada = tecnico.Atualizacoes.Last();
        Assert.Equal("ATIVA", retirada.GetProperty("status").GetString()); // a sessão continua, só vendo
        Assert.NotEqual(JsonValueKind.Null, retirada.GetProperty("controleRetiradoEm").ValueKind);

        // Repetido: não registra de novo nem muda a hora.
        await a.AtualizarAsync(sessaoId, "ATIVA", controleRetirado: true);
        var registro = (await Historico(a.Agente)).Single(s => s.GetProperty("id").GetGuid() == sessaoId);
        Assert.True(registro.GetProperty("controle").GetBoolean());
        Assert.Equal(retirada.GetProperty("controleRetiradoEm").GetDateTimeOffset(), registro.GetProperty("controleRetiradoEm").GetDateTimeOffset());

        var auditoria = await AuditoriaAsync(a.Agente);
        Assert.Single(auditoria, e => e.GetProperty("acao").GetString() == "SESSAO_REMOTA_CONTROLE_RETIRADO");
        Assert.Contains("ver e controlar", Detalhes(auditoria, "SESSAO_REMOTA_SOLICITADA"));
        Assert.Contains("Só ver", Detalhes(auditoria, "SESSAO_REMOTA_CONTROLE_RETIRADO"));
    }

    [Fact]
    public async Task So_ver_numa_sessao_sem_controle_e_ignorado()
    {
        var a = await AgenteAsync();
        await using var _ = a.Agente;
        await using var tecnico = await TecnicoAsync();
        var sessaoId = Id(await tecnico.IniciarAsync(a.Agente.DispositivoId));

        await a.AtualizarAsync(sessaoId, "CONECTANDO");
        await a.AtualizarAsync(sessaoId, "ATIVA");
        await tecnico.EsperarStatusAsync("ATIVA");
        await a.AtualizarAsync(sessaoId, "ATIVA", controleRetirado: true);

        var registro = (await Historico(a.Agente)).Single(s => s.GetProperty("id").GetGuid() == sessaoId);
        Assert.False(registro.GetProperty("controle").GetBoolean());
        Assert.Equal(JsonValueKind.Null, registro.GetProperty("controleRetiradoEm").ValueKind);
        Assert.DoesNotContain(await AuditoriaAsync(a.Agente), e => e.GetProperty("acao").GetString() == "SESSAO_REMOTA_CONTROLE_RETIRADO");
    }

    // ---------- Regras ----------

    [Fact]
    public async Task Uma_sessao_por_vez_e_computador_offline_sao_recusados()
    {
        var a = await AgenteAsync();
        await using var _ = a.Agente;
        await using var tecnico = await TecnicoAsync();
        await using var outro = await TecnicoAsync(ApiFactory.Admin);
        await tecnico.IniciarAsync(a.Agente.DispositivoId);

        var ocupado = await Assert.ThrowsAsync<HubException>(() => outro.IniciarAsync(a.Agente.DispositivoId));
        Assert.Contains("Já existe uma sessão", ocupado.Message);

        await using var desligado = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var offline = await Assert.ThrowsAsync<HubException>(() => tecnico.IniciarAsync(desligado.DispositivoId));
        Assert.Contains("offline", offline.Message);

        var semMotivo = await Assert.ThrowsAsync<HubException>(() => tecnico.IniciarAsync(desligado.DispositivoId, "ok"));
        Assert.Contains("motivo", semMotivo.Message);
    }

    [Fact]
    public async Task Usuario_comum_nao_entra_no_hub_e_token_na_url_so_vale_no_hub()
    {
        var (_, email) = await api.CriarUsuarioAsync("USUARIO");
        await Assert.ThrowsAnyAsync<Exception>(() => TecnicoAcessoRemoto.ConectarAsync(api, email));

        // Fora do hub, ?access_token= é ignorado (tokens em URL acabam em logs).
        var token = await api.LoginAsync(ApiFactory.Tecnico);
        var semCabecalho = api.CreateClient();
        var resposta = await semCabecalho.GetAsync($"/api/dispositivos?access_token={Uri.EscapeDataString(token)}");
        Assert.Equal(HttpStatusCode.Unauthorized, resposta.StatusCode);
    }

    [Fact]
    public async Task Ninguem_mexe_na_sessao_dos_outros()
    {
        var a = await AgenteAsync();
        await using var _ = a.Agente;
        await using var tecnico = await TecnicoAsync();
        await using var intruso = await TecnicoAsync(ApiFactory.Admin);
        await using var outraAba = await TecnicoAsync(); // mesmo técnico, outra conexão
        var sessaoId = Id(await tecnico.IniciarAsync(a.Agente.DispositivoId));

        // Outro técnico — nem o mesmo técnico em outra aba — injeta sinais ou encerra.
        foreach (var alheio in new[] { intruso, outraAba })
        {
            await Assert.ThrowsAsync<HubException>(() => alheio.Conexao.InvokeAsync("EnviarSinal", new { sessaoId, tipo = "answer", sdp = "x" }));
            await Assert.ThrowsAsync<HubException>(() => alheio.Conexao.InvokeAsync("EncerrarSessao", sessaoId));
        }

        // O navegador não manda oferta; o agente não manda resposta.
        await Assert.ThrowsAsync<HubException>(() => tecnico.Conexao.InvokeAsync("EnviarSinal", new { sessaoId, tipo = "offer", sdp = "x" }));
        await Assert.ThrowsAsync<HubException>(() => a.SinalAsync(sessaoId, "answer", sdp: "x"));

        // Agente de outro computador não atualiza a sessão.
        var outroAgente = await AgenteAsync();
        await using var __ = outroAgente.Agente;
        await Assert.ThrowsAsync<HubException>(() => outroAgente.AtualizarAsync(sessaoId, "ATIVA"));
        await Assert.ThrowsAsync<HubException>(() => outroAgente.SinalAsync(sessaoId, "offer", sdp: "x"));

        Assert.Empty(a.Sinais);
        Assert.Empty(tecnico.Sinais);
    }

    // ---------- Quedas ----------

    [Fact]
    public async Task Tecnico_que_fecha_a_tela_interrompe_a_sessao_e_o_agente_e_avisado()
    {
        var a = await AgenteAsync();
        await using var _ = a.Agente;
        var tecnico = await TecnicoAsync();
        var sessaoId = Id(await tecnico.IniciarAsync(a.Agente.DispositivoId));
        await a.AtualizarAsync(sessaoId, "ATIVA");

        await tecnico.DisposeAsync();

        await Esperar.AteAsync(() => Task.FromResult(a.Encerramentos.Contains(sessaoId)));
        var registro = (await Historico(a.Agente)).Single(s => s.GetProperty("id").GetGuid() == sessaoId);
        Assert.Equal("INTERROMPIDA", registro.GetProperty("status").GetString());
        Assert.Contains("técnico", registro.GetProperty("mensagem").GetString());
    }

    [Fact]
    public async Task Agente_que_cai_interrompe_a_sessao_e_o_tecnico_e_avisado()
    {
        var a = await AgenteAsync();
        await using var _ = a.Agente;
        await using var tecnico = await TecnicoAsync();
        var sessaoId = Id(await tecnico.IniciarAsync(a.Agente.DispositivoId));

        await a.Conexao.StopAsync();

        var interrompida = await tecnico.EsperarStatusAsync("INTERROMPIDA");
        Assert.Equal(sessaoId, interrompida.GetProperty("id").GetGuid());
        Assert.Contains("computador caiu", interrompida.GetProperty("mensagem").GetString());
    }

    // ---------- Sessões do Windows (Parte 4c) ----------

    private static readonly object[] DuasSessoes =
    [
        new { id = 1, usuario = @"EMPRESA\joao", tipo = "CONSOLE", estado = "ATIVA" },
        new { id = 3, usuario = @"EMPRESA\maria", tipo = "RDP", estado = "ATIVA" },
        new { id = 4, usuario = @"EMPRESA\pedro", tipo = "RDP", estado = "DESCONECTADA" }
    ];

    [Fact]
    public async Task Sessoes_do_Windows_informadas_pelo_agente_aparecem_no_dispositivo_e_somem_quando_ele_cai()
    {
        var a = await AgenteAsync(DuasSessoes);
        await using var _ = a.Agente;

        var sessoes = (await a.Agente.ObterComoEquipeAsync()).GetProperty("sessoesWindows").EnumerateArray().ToList();
        Assert.Equal([1, 3, 4], sessoes.Select(s => s.GetProperty("id").GetInt32()));
        Assert.Equal("RDP", sessoes[1].GetProperty("tipo").GetString());
        Assert.Equal(@"EMPRESA\maria", sessoes[1].GetProperty("usuario").GetString());
        Assert.Equal("DESCONECTADA", sessoes[2].GetProperty("estado").GetString());

        // A lista muda (ex.: alguém entrou por RDP): a nova identificação substitui a anterior.
        await a.Conexao.InvokeAsync("AtualizarIdentificacao", Identificacao(a.Agente, [DuasSessoes[0]]));
        Assert.Single((await a.Agente.ObterComoEquipeAsync()).GetProperty("sessoesWindows").EnumerateArray());

        await a.Conexao.StopAsync();
        await Esperar.AteAsync(async () => !(await a.Agente.ObterComoEquipeAsync()).GetProperty("online").GetBoolean());
        Assert.Empty((await a.Agente.ObterComoEquipeAsync()).GetProperty("sessoesWindows").EnumerateArray());
    }

    [Fact]
    public async Task Identificacao_com_sessoes_invalidas_e_recusada()
    {
        var a = await AgenteAsync();
        await using var _ = a.Agente;

        object[][] invalidas =
        [
            [new { id = 0, usuario = "x", tipo = "CONSOLE", estado = "ATIVA" }],
            [new { id = 2, usuario = "x", tipo = "SERVICO", estado = "ATIVA" }],
            [new { id = 2, usuario = "x", tipo = "RDP", estado = "OCIOSA" }],
            [new { id = 2, usuario = new string('u', 257), tipo = "RDP", estado = "ATIVA" }],
            [DuasSessoes[1], DuasSessoes[1]],
            [.. Enumerable.Range(1, 65).Select(i => (object)new { id = i, usuario = "x", tipo = "RDP", estado = "ATIVA" })]
        ];
        foreach (var sessoes in invalidas)
        {
            var erro = await Assert.ThrowsAsync<HubException>(() => a.Conexao.InvokeAsync("AtualizarIdentificacao", Identificacao(a.Agente, sessoes)));
            Assert.Contains("Windows", erro.Message);
        }

        // Sem usuário (tela de login do console) e 64 sessões ainda valem.
        await a.Conexao.InvokeAsync("AtualizarIdentificacao", Identificacao(a.Agente,
            [new { id = 1, usuario = (string?)null, tipo = "CONSOLE", estado = "ATIVA" }]));
        await a.Conexao.InvokeAsync("AtualizarIdentificacao", Identificacao(a.Agente,
            [.. Enumerable.Range(1, 64).Select(i => (object)new { id = i, usuario = "x", tipo = "RDP", estado = "ATIVA" })]));
        Assert.Equal(64, (await a.Agente.ObterComoEquipeAsync()).GetProperty("sessoesWindows").GetArrayLength());
    }

    [Fact]
    public async Task Sessao_do_Windows_escolhida_chega_ao_agente_e_fica_na_auditoria()
    {
        var a = await AgenteAsync(DuasSessoes);
        await using var _ = a.Agente;
        await using var tecnico = await TecnicoAsync();

        await tecnico.IniciarAsync(a.Agente.DispositivoId, sessaoWindows: 3);

        await Esperar.AteAsync(() => Task.FromResult(!a.Pedidos.IsEmpty));
        Assert.Equal(3, a.Pedidos.Single().GetProperty("sessaoWindows").GetInt32());
        Assert.Contains(@"(sessão 3 do Windows, RDP, EMPRESA\maria)", Detalhes(await AuditoriaAsync(a.Agente), "SESSAO_REMOTA_SOLICITADA"));
    }

    [Fact]
    public async Task Sem_escolha_o_agente_recebe_sessao_vazia_e_decide_sozinho()
    {
        var a = await AgenteAsync(DuasSessoes);
        await using var _ = a.Agente;
        await using var tecnico = await TecnicoAsync();

        await tecnico.IniciarAsync(a.Agente.DispositivoId);

        await Esperar.AteAsync(() => Task.FromResult(!a.Pedidos.IsEmpty));
        Assert.Equal(JsonValueKind.Null, a.Pedidos.Single().GetProperty("sessaoWindows").ValueKind);
        Assert.DoesNotContain("do Windows", Detalhes(await AuditoriaAsync(a.Agente), "SESSAO_REMOTA_SOLICITADA"));
    }

    [Fact]
    public async Task Sessao_do_Windows_inexistente_ou_desconectada_e_recusada_sem_criar_sessao()
    {
        var a = await AgenteAsync(DuasSessoes);
        await using var _ = a.Agente;
        await using var tecnico = await TecnicoAsync();

        var inexistente = await Assert.ThrowsAsync<HubException>(() => tecnico.IniciarAsync(a.Agente.DispositivoId, sessaoWindows: 9));
        Assert.Contains("sessão 9 do Windows não existe mais", inexistente.Message);

        var desconectada = await Assert.ThrowsAsync<HubException>(() => tecnico.IniciarAsync(a.Agente.DispositivoId, sessaoWindows: 4));
        Assert.Contains(@"EMPRESA\pedro está desconectada", desconectada.Message);

        var invalida = await Assert.ThrowsAsync<HubException>(() => tecnico.IniciarAsync(a.Agente.DispositivoId, sessaoWindows: 0));
        Assert.Contains("Sessão do Windows inválida", invalida.Message);

        Assert.True(a.Pedidos.IsEmpty);
        Assert.Empty(await Historico(a.Agente));
    }

    private static object Identificacao(AgenteDeTeste agente, object[] sessoes) => new
    {
        hostname = agente.Hostname,
        sistemaOperacional = "Microsoft Windows Server 2022 Datacenter",
        versaoSistema = "10.0.20348",
        tipoInstalacao = "Server Core",
        arquitetura = "X64",
        versaoAgente = "1.0.0-teste",
        sessoes
    };

    // ---------- TURN ----------

    [Fact]
    public void Credencial_TURN_e_temporaria_e_assinada_com_o_segredo_do_coturn()
    {
        var agora = new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
        var opcoes = Options.Create(new AcessoRemotoOptions
        {
            Stun = ["stun:turn.empresa.com:3478"],
            Turn = new() { Urls = ["turn:turn.empresa.com:3478?transport=udp"], SegredoCompartilhado = "segredo-de-teste", ValidadeMinutos = 10 }
        });
        var sessao = Guid.Parse("0193b0a0-0000-7000-8000-000000000001");

        var servidores = new ServidoresIce(opcoes, new RelogioFixo(agora)).Para(sessao);

        Assert.Equal(2, servidores.Count);
        Assert.Null(servidores[0].Credencial);
        var turn = servidores[1];
        Assert.Equal($"{agora.AddMinutes(10).ToUnixTimeSeconds()}:{sessao:N}", turn.Usuario);
        // Mesmo cálculo do coturn (use-auth-secret): Base64(HMAC-SHA1(segredo, usuário)).
        Assert.Equal(Convert.ToBase64String(System.Security.Cryptography.HMACSHA1.HashData(
            "segredo-de-teste"u8.ToArray(), System.Text.Encoding.UTF8.GetBytes(turn.Usuario!))), turn.Credencial);
        Assert.DoesNotContain("segredo-de-teste", turn.Credencial);
    }

    [Fact]
    public void URLs_em_branco_do_ambiente_sao_ignoradas()
    {
        var opcoes = Options.Create(new AcessoRemotoOptions
        {
            Stun = [""],
            Turn = new() { Urls = [" ", "turn:turn.empresa.com:3478?transport=tcp"], SegredoCompartilhado = "s" }
        });

        var servidores = new ServidoresIce(opcoes, TimeProvider.System).Para(Guid.NewGuid());

        Assert.Equal(["turn:turn.empresa.com:3478?transport=tcp"], Assert.Single(servidores).Urls);
        Assert.Empty(new ServidoresIce(Options.Create(new AcessoRemotoOptions
        {
            Turn = new() { Urls = [""], SegredoCompartilhado = "s" }
        }), TimeProvider.System).Para(Guid.NewGuid()));
    }

    [Fact]
    public void Sem_segredo_o_TURN_nao_e_oferecido()
    {
        var opcoes = Options.Create(new AcessoRemotoOptions { Turn = new() { Urls = ["turn:x:3478"] } });

        Assert.Empty(new ServidoresIce(opcoes, TimeProvider.System).Para(Guid.NewGuid()));
    }

    // ---------- Apoio ----------

    private async Task<List<JsonElement>> Historico(AgenteDeTeste agente)
    {
        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);
        var corpo = await (await tecnico.GetAsync($"/api/dispositivos/{agente.DispositivoId}/sessoes-remotas")).EsperarAsync(HttpStatusCode.OK);
        return [.. corpo.GetProperty("itens").EnumerateArray()];
    }

    private async Task<List<JsonElement>> AuditoriaAsync(AgenteDeTeste agente)
    {
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        var corpo = await admin.GetFromJsonAsync<JsonElement>($"/api/dispositivos/auditoria?dispositivoId={agente.DispositivoId}&tamanhoPagina=50");
        return [.. corpo.GetProperty("itens").EnumerateArray()];
    }
}
