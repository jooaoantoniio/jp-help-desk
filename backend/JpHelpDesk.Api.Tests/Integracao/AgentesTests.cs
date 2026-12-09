using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.SignalR.Client;

namespace JpHelpDesk.Api.Tests.Integracao;

/// <summary>
/// Remote Management, Fase 1: registro, identidade, autenticação, canal WSS, heartbeat, status
/// online/offline, logs remotos e revogação — de ponta a ponta, pela API e pelo hub reais.
/// </summary>
public class AgentesTests(ApiFactory api)
{
    // ---------- Tokens de instalação ----------

    [Fact]
    public async Task Token_de_instalacao_aparece_uma_unica_vez_e_lista_nao_expoe_o_valor()
    {
        var token = await AgenteDeTeste.CriarTokenRegistroAsync(api);
        Assert.StartsWith("jpa_", token);

        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        var texto = await (await admin.GetAsync("/api/dispositivos/tokens-registro")).Content.ReadAsStringAsync();

        Assert.DoesNotContain(token, texto);
        Assert.Contains(token[..10], texto); // só o prefixo, para identificação
    }

    [Theory]
    [InlineData(ApiFactory.Tecnico)]
    [InlineData(ApiFactory.Usuario)]
    public async Task Somente_admin_cria_token_de_instalacao(string email)
    {
        var cliente = await api.ClienteComoAsync(email);

        var resposta = await cliente.PostAsJsonAsync("/api/dispositivos/tokens-registro", new { descricao = "Não deve criar" });

        await resposta.EsperarAsync(HttpStatusCode.Forbidden);
    }

    // ---------- Registro ----------

    [Fact]
    public async Task Agente_se_registra_e_a_equipe_ve_o_equipamento()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();

        var dispositivo = await agente.ObterComoEquipeAsync();

        Assert.Equal(agente.Hostname, dispositivo.GetProperty("hostname").GetString());
        Assert.Equal("Server Core", dispositivo.GetProperty("tipoInstalacao").GetString());
        Assert.False(dispositivo.GetProperty("online").GetBoolean());
        Assert.True(dispositivo.GetProperty("ativo").GetBoolean());
        var esperada = Convert.ToHexStringLower(SHA256.HashData(agente.Chave.ExportSubjectPublicKeyInfo()));
        Assert.Equal(esperada, dispositivo.GetProperty("impressaoDigitalChave").GetString());
    }

    [Fact]
    public async Task Usuario_comum_nao_acessa_dispositivos()
    {
        var cliente = await api.ClienteComoAsync(ApiFactory.Usuario);

        await (await cliente.GetAsync("/api/dispositivos")).EsperarAsync(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Registro_com_token_inexistente_e_recusado()
    {
        await using var agente = new AgenteDeTeste(api);

        var corpo = await (await agente.RegistrarAsync("jpa_token-que-nao-existe")).EsperarAsync(HttpStatusCode.Unauthorized);

        Assert.Equal("Token de registro inválido, expirado ou esgotado.", corpo.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Token_de_uso_unico_nao_registra_segundo_computador()
    {
        var token = await AgenteDeTeste.CriarTokenRegistroAsync(api, usosMaximos: 1);
        await using var primeiro = new AgenteDeTeste(api);
        await using var segundo = new AgenteDeTeste(api);

        await (await primeiro.RegistrarAsync(token)).EsperarAsync(HttpStatusCode.Created);
        await (await segundo.RegistrarAsync(token)).EsperarAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Token_revogado_nao_registra()
    {
        var token = await AgenteDeTeste.CriarTokenRegistroAsync(api, usosMaximos: 5);
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        var tokens = await (await admin.GetAsync("/api/dispositivos/tokens-registro")).EsperarAsync(HttpStatusCode.OK);
        var id = tokens.EnumerateArray().First(t => t.GetProperty("prefixo").GetString() == token[..10]).GetProperty("id").GetInt32();
        await (await admin.DeleteAsync($"/api/dispositivos/tokens-registro/{id}")).EsperarAsync(HttpStatusCode.NoContent);

        await using var agente = new AgenteDeTeste(api);
        await (await agente.RegistrarAsync(token)).EsperarAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Chave_que_nao_e_ecdsa_p256_e_recusada()
    {
        await using var agente = new AgenteDeTeste(api);
        using var rsa = RSA.Create(2048);
        var token = await AgenteDeTeste.CriarTokenRegistroAsync(api);

        var resposta = await api.CreateClient().PostAsJsonAsync("/api/agentes/registro",
            agente.DadosRegistro(token, rsa.ExportSubjectPublicKeyInfo()));

        await resposta.EsperarAsync(HttpStatusCode.BadRequest);
    }

    // ---------- Autenticação ----------

    [Fact]
    public async Task Desafio_assinado_com_a_chave_errada_e_recusado()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        using var outraChave = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var desafio = await agente.ObterDesafioAsync();

        var assinaturaFalsa = Convert.ToBase64String(outraChave.SignData(
            Services.Agentes.ChavePublicaAgente.MensagemDesafio(agente.DispositivoId, desafio), HashAlgorithmName.SHA256));

        await (await agente.AutenticarAsync(desafio, assinaturaFalsa)).EsperarAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Desafio_nao_pode_ser_reutilizado()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var desafio = await agente.ObterDesafioAsync();
        var assinatura = agente.Assinar(desafio);

        await (await agente.AutenticarAsync(desafio, assinatura)).EsperarAsync(HttpStatusCode.OK);
        await (await agente.AutenticarAsync(desafio, assinatura)).EsperarAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Token_de_agente_nao_vale_nos_endpoints_de_usuario()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var token = await agente.ObterTokenAsync();

        await (await api.ClienteComToken(token).GetAsync("/api/chamados")).EsperarAsync(HttpStatusCode.Unauthorized);
        await (await api.ClienteComToken(token).GetAsync("/api/dispositivos")).EsperarAsync(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Token_de_usuario_nao_conecta_no_hub_dos_agentes()
    {
        await using var agente = new AgenteDeTeste(api);
        var tokenAdmin = await api.LoginAsync(ApiFactory.Admin);

        await Assert.ThrowsAnyAsync<Exception>(() => agente.ConectarAsync(tokenAdmin));
    }

    // ---------- Canal WSS, heartbeat, status, logs ----------

    [Fact]
    public async Task Conectado_fica_online_e_ao_desconectar_fica_offline()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarAsync(await agente.ObterTokenAsync());

        // O StartAsync do cliente retorna no handshake; o OnConnectedAsync do servidor termina logo depois.
        await EsperarAsync(async () =>
        {
            var online = await agente.ObterComoEquipeAsync();
            return online.GetProperty("online").GetBoolean()
                && online.GetProperty("ultimoContatoEm").ValueKind != System.Text.Json.JsonValueKind.Null;
        });

        await conexao.StopAsync();

        await EsperarAsync(async () => !(await agente.ObterComoEquipeAsync()).GetProperty("online").GetBoolean());
    }

    [Fact]
    public async Task Heartbeat_identificacao_e_logs_remotos_chegam_ao_backend()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarAsync(await agente.ObterTokenAsync());

        var horaServidor = await conexao.InvokeAsync<DateTimeOffset>("Heartbeat");
        Assert.True(horaServidor > DateTimeOffset.UtcNow.AddMinutes(-1));

        await conexao.InvokeAsync("AtualizarIdentificacao", new
        {
            hostname = "NOVO-NOME", sistemaOperacional = "Microsoft Windows 11 Pro", versaoSistema = "10.0.26100",
            tipoInstalacao = "Client", arquitetura = "X64", versaoAgente = "1.0.1"
        });

        await conexao.InvokeAsync("EnviarLogs", new[]
        {
            new { nivel = "ERROR", origem = "Teste", mensagem = "Falha simulada pelo teste", ocorridoEm = DateTimeOffset.UtcNow },
            new { nivel = "INFORMATION", origem = "Teste", mensagem = "Ignorado: só avisos e erros", ocorridoEm = DateTimeOffset.UtcNow }
        });

        var dispositivo = await agente.ObterComoEquipeAsync();
        Assert.Equal("NOVO-NOME", dispositivo.GetProperty("hostname").GetString());
        Assert.Equal("1.0.1", dispositivo.GetProperty("versaoAgente").GetString());

        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);
        var logs = await (await tecnico.GetAsync($"/api/dispositivos/{agente.DispositivoId}/logs")).EsperarAsync(HttpStatusCode.OK);
        var log = Assert.Single(logs.GetProperty("itens").EnumerateArray());
        Assert.Equal("ERROR", log.GetProperty("nivel").GetString());
    }

    // ---------- Revogação ----------

    [Fact]
    public async Task Revogar_derruba_a_conexao_e_impede_nova_autenticacao()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var token = await agente.ObterTokenAsync();
        var conexao = await agente.ConectarAsync(token);
        var fechou = new TaskCompletionSource();
        conexao.Closed += _ => { fechou.TrySetResult(); return Task.CompletedTask; };
        await EsperarAsync(async () => (await agente.ObterComoEquipeAsync()).GetProperty("online").GetBoolean());

        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        await (await admin.DeleteAsync($"/api/dispositivos/{agente.DispositivoId}")).EsperarAsync(HttpStatusCode.NoContent);

        await fechou.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(HubConnectionState.Disconnected, conexao.State);

        // Nem o token ainda dentro da validade, nem um token novo.
        await Assert.ThrowsAnyAsync<Exception>(() => agente.ConectarAsync(token));
        var desafio = await agente.ObterDesafioAsync();
        await (await agente.AutenticarAsync(desafio, agente.Assinar(desafio))).EsperarAsync(HttpStatusCode.Forbidden);

        // Tudo auditado.
        var auditoria = await (await admin.GetAsync($"/api/dispositivos/auditoria?dispositivoId={agente.DispositivoId}"))
            .EsperarAsync(HttpStatusCode.OK);
        var acoes = auditoria.GetProperty("itens").EnumerateArray().Select(e => e.GetProperty("acao").GetString()).ToList();
        Assert.Contains("DISPOSITIVO_REGISTRADO", acoes);
        Assert.Contains("DISPOSITIVO_REVOGADO", acoes);
    }

    [Fact]
    public async Task Tecnico_nao_revoga_dispositivo()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);

        await (await tecnico.DeleteAsync($"/api/dispositivos/{agente.DispositivoId}")).EsperarAsync(HttpStatusCode.Forbidden);
    }

    private static async Task EsperarAsync(Func<Task<bool>> condicao)
    {
        for (var tentativa = 0; tentativa < 50; tentativa++)
        {
            if (await condicao())
            {
                return;
            }

            await Task.Delay(100);
        }

        Assert.Fail("A condição não foi atendida em 5 segundos.");
    }
}
