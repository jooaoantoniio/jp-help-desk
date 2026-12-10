using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using JpHelpDesk.Api.Data;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Models.Enums;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace JpHelpDesk.Api.Tests.Integracao;

/// <summary>
/// Remote Management, Fase 3: terminal remoto. Permissão individual concedida por ADMIN, trava local da máquina,
/// um comando por vez, saída incremental, cancelamento, queda da conexão, limites e auditoria.
/// O agente aqui é o <see cref="AgenteDeTeste"/> (protocolo do hub à mão); o ciclo com o agente real
/// (processo de verdade) está em AgenteRealTests.
/// </summary>
public class ComandosRemotosTests(ApiFactory api)
{
    // ---------- Fluxo completo ----------

    [Fact]
    public async Task Tecnico_autorizado_executa_e_acompanha_a_saida_ate_o_fim()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync();
        var recebido = Receber<JsonElement>(conexao, "ExecutarComando");
        var (tecnico, tecnicoId) = await TecnicoComPermissaoAsync();

        var criado = await (await tecnico.PostAsJsonAsync(Rota(agente), Pedido("Get-Service Spooler")))
            .EsperarAsync(HttpStatusCode.Accepted);
        var comandoId = criado.GetProperty("id").GetGuid();
        Assert.Equal("PENDENTE", criado.GetProperty("status").GetString());

        // O agente recebe exatamente o que foi pedido.
        var mensagem = await recebido.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(comandoId, mensagem.GetProperty("comandoId").GetGuid());
        Assert.Equal("POWERSHELL", mensagem.GetProperty("shell").GetString());
        Assert.Equal("Get-Service Spooler", mensagem.GetProperty("comando").GetString());
        Assert.Equal(60, mensagem.GetProperty("timeoutSegundos").GetInt32());

        Assert.True(await conexao.InvokeAsync<bool>("IniciarComando", comandoId));
        await conexao.InvokeAsync("EnviarSaidaComando", Saida(comandoId, 0, "SAIDA", "Status   Name\r\n"));
        await conexao.InvokeAsync("EnviarSaidaComando", Saida(comandoId, 1, "ERRO", "aviso\r\n"));

        var emExecucao = await ObterAsync(tecnico, agente, comandoId);
        Assert.Equal("EXECUTANDO", emExecucao.GetProperty("comando").GetProperty("status").GetString());

        await conexao.InvokeAsync("FinalizarComando", new { comandoId, status = "CONCLUIDO", codigoSaida = 0, saidaTruncada = false });

        var final = await ObterAsync(tecnico, agente, comandoId);
        var comando = final.GetProperty("comando");
        Assert.Equal("CONCLUIDO", comando.GetProperty("status").GetString());
        Assert.Equal(0, comando.GetProperty("codigoSaida").GetInt32());
        Assert.Equal(tecnicoId, comando.GetProperty("usuario").GetProperty("id").GetInt32());
        Assert.Equal("Chamado #42: impressora parada", comando.GetProperty("motivo").GetString());
        Assert.NotEqual(JsonValueKind.Null, comando.GetProperty("iniciadoEm").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, comando.GetProperty("finalizadoEm").ValueKind);
        Assert.Equal(["SAIDA", "ERRO"], final.GetProperty("saidas").EnumerateArray().Select(s => s.GetProperty("fluxo").GetString()));

        // Leitura incremental: só o que veio depois do trecho 0.
        var resto = await ObterAsync(tecnico, agente, comandoId, aPartirDe: 1);
        Assert.Equal(["aviso\r\n"], resto.GetProperty("saidas").EnumerateArray().Select(s => s.GetProperty("texto").GetString()));

        // Histórico e auditoria.
        var historico = await (await tecnico.GetAsync(Rota(agente))).EsperarAsync(HttpStatusCode.OK);
        Assert.Equal(comandoId, historico.GetProperty("itens")[0].GetProperty("id").GetGuid());

        var auditoria = await AuditoriaAsync(agente);
        Assert.Contains(auditoria, e => e.GetProperty("acao").GetString() == "COMANDO_SOLICITADO"
            && e.GetProperty("detalhes").GetString()!.Contains("Get-Service Spooler")
            && e.GetProperty("detalhes").GetString()!.Contains("impressora parada"));
    }

    [Fact]
    public async Task Dispositivo_informa_se_o_terminal_esta_liberado_na_maquina()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        Assert.False((await agente.ObterComoEquipeAsync()).GetProperty("terminalRemotoHabilitado").GetBoolean());

        await agente.ConectarComTerminalAsync();

        Assert.True((await agente.ObterComoEquipeAsync()).GetProperty("terminalRemotoHabilitado").GetBoolean());
    }

    // ---------- Autorização ----------

    [Fact]
    public async Task Sem_a_permissao_nao_executa_e_a_tentativa_fica_na_auditoria()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        await agente.ConectarComTerminalAsync();
        var (tecnico, _) = await TecnicoAsync();

        var problema = await (await tecnico.PostAsJsonAsync(Rota(agente), Pedido("whoami"))).EsperarAsync(HttpStatusCode.Forbidden);
        Assert.Contains("Terminal remoto", problema.GetProperty("detail").GetString());

        // Sem a permissão também não vê o histórico (a saída pode ter dados sensíveis)...
        await (await tecnico.GetAsync(Rota(agente))).EsperarAsync(HttpStatusCode.Forbidden);

        // ...e a tentativa fica registrada.
        Assert.Contains(await AuditoriaAsync(agente), e => e.GetProperty("acao").GetString() == "COMANDO_NEGADO");
    }

    [Fact]
    public async Task Admin_tambem_precisa_da_permissao_para_executar_mas_ve_o_historico()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        await agente.ConectarComTerminalAsync();
        var (outroAdmin, _) = await UsuarioAsync("ADMIN");

        await (await outroAdmin.PostAsJsonAsync(Rota(agente), Pedido("whoami"))).EsperarAsync(HttpStatusCode.Forbidden);
        await (await outroAdmin.GetAsync(Rota(agente))).EsperarAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Usuario_comum_nao_acessa_o_terminal()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var usuario = await api.ClienteComoAsync(ApiFactory.Usuario);

        await (await usuario.PostAsJsonAsync(Rota(agente), Pedido("whoami"))).EsperarAsync(HttpStatusCode.Forbidden);
        await (await usuario.GetAsync(Rota(agente))).EsperarAsync(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Permissao_concedida_e_retirada_por_admin_vale_na_hora_e_fica_na_auditoria()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync();
        var (tecnico, tecnicoId) = await TecnicoComPermissaoAsync();
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);

        var usuario = await (await admin.GetAsync($"/api/usuarios/{tecnicoId}")).EsperarAsync(HttpStatusCode.OK);
        Assert.True(usuario.GetProperty("terminalRemoto").GetBoolean());

        var criado = await (await tecnico.PostAsJsonAsync(Rota(agente), Pedido("whoami"))).EsperarAsync(HttpStatusCode.Accepted);
        await FinalizarAsync(conexao, criado.GetProperty("id").GetGuid());

        await AlterarPermissaoAsync(tecnicoId, false);

        // Mesmo token de login: a permissão é conferida no banco a cada comando.
        await (await tecnico.PostAsJsonAsync(Rota(agente), Pedido("whoami"))).EsperarAsync(HttpStatusCode.Forbidden);

        var email = usuario.GetProperty("email").GetString()!;
        using var escopo = api.Services.CreateScope();
        var acoes = escopo.ServiceProvider.GetRequiredService<AppDbContext>().EventosAuditoria
            .Where(e => e.Detalhes.Contains(email))
            .Select(e => e.Acao)
            .ToList();
        Assert.Contains("PERMISSAO_TERMINAL_CONCEDIDA", acoes);
        Assert.Contains("PERMISSAO_TERMINAL_REVOGADA", acoes);
    }

    [Fact]
    public async Task Perfil_usuario_nao_recebe_a_permissao_e_tecnico_nao_concede()
    {
        var (_, usuarioId) = await UsuarioAsync("USUARIO");
        var (tecnico, tecnicoId) = await TecnicoAsync();
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);

        await (await admin.PutAsJsonAsync($"/api/usuarios/{usuarioId}/terminal-remoto", new { permitido = true }))
            .EsperarAsync(HttpStatusCode.BadRequest);
        await (await tecnico.PutAsJsonAsync($"/api/usuarios/{tecnicoId}/terminal-remoto", new { permitido = true }))
            .EsperarAsync(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Rebaixar_para_usuario_retira_a_permissao()
    {
        var (_, tecnicoId) = await TecnicoComPermissaoAsync();
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        var atual = await (await admin.GetAsync($"/api/usuarios/{tecnicoId}")).EsperarAsync(HttpStatusCode.OK);

        var alterado = await (await admin.PutAsJsonAsync($"/api/usuarios/{tecnicoId}", new
        {
            nome = atual.GetProperty("nome").GetString(),
            email = atual.GetProperty("email").GetString(),
            perfil = "USUARIO"
        })).EsperarAsync(HttpStatusCode.OK);

        Assert.False(alterado.GetProperty("terminalRemoto").GetBoolean());
    }

    // ---------- Regras de execução ----------

    [Fact]
    public async Task Terminal_nao_liberado_na_maquina_recusa_o_pedido()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        await agente.ConectarComTerminalAsync(liberado: false);
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var problema = await (await tecnico.PostAsJsonAsync(Rota(agente), Pedido("whoami"))).EsperarAsync(HttpStatusCode.BadRequest);

        Assert.Contains("não está liberado neste computador", problema.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Computador_offline_responde_409()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync();
        await conexao.StopAsync();
        await Esperar.AteAsync(async () => !(await agente.ObterComoEquipeAsync()).GetProperty("online").GetBoolean());
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var problema = await (await tecnico.PostAsJsonAsync(Rota(agente), Pedido("whoami"))).EsperarAsync(HttpStatusCode.Conflict);

        Assert.Contains("offline", problema.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Um_comando_por_vez_em_cada_computador()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync();
        var (tecnico, _) = await TecnicoComPermissaoAsync();
        var (outro, _) = await TecnicoComPermissaoAsync();

        var primeiro = await (await tecnico.PostAsJsonAsync(Rota(agente), Pedido("ping -n 30 127.0.0.1"))).EsperarAsync(HttpStatusCode.Accepted);
        await (await outro.PostAsJsonAsync(Rota(agente), Pedido("whoami"))).EsperarAsync(HttpStatusCode.Conflict);

        await FinalizarAsync(conexao, primeiro.GetProperty("id").GetGuid());

        await (await outro.PostAsJsonAsync(Rota(agente), Pedido("whoami"))).EsperarAsync(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task Cancelamento_chega_ao_agente_e_registra_quem_cancelou()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync();
        var cancelado = Receber<Guid>(conexao, "CancelarComando");
        var (tecnico, tecnicoId) = await TecnicoComPermissaoAsync();
        var criado = await (await tecnico.PostAsJsonAsync(Rota(agente), Pedido("ping -t 127.0.0.1"))).EsperarAsync(HttpStatusCode.Accepted);
        var comandoId = criado.GetProperty("id").GetGuid();
        Assert.True(await conexao.InvokeAsync<bool>("IniciarComando", comandoId));

        await (await tecnico.PostAsync($"{Rota(agente)}/{comandoId}/cancelamento", null)).EsperarAsync(HttpStatusCode.Accepted);

        Assert.Equal(comandoId, await cancelado.WaitAsync(TimeSpan.FromSeconds(10)));
        await conexao.InvokeAsync("FinalizarComando", new { comandoId, status = "CANCELADO", saidaTruncada = false });

        var comando = (await ObterAsync(tecnico, agente, comandoId)).GetProperty("comando");
        Assert.Equal("CANCELADO", comando.GetProperty("status").GetString());
        Assert.Equal(tecnicoId, comando.GetProperty("canceladoPor").GetProperty("id").GetInt32());
        Assert.Contains(await AuditoriaAsync(agente), e => e.GetProperty("acao").GetString() == "COMANDO_CANCELADO");

        // Cancelar de novo um comando que já terminou.
        await (await tecnico.PostAsync($"{Rota(agente)}/{comandoId}/cancelamento", null)).EsperarAsync(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Cancelado_antes_de_comecar_o_agente_nao_executa()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync();
        var (tecnico, _) = await TecnicoComPermissaoAsync();
        var criado = await (await tecnico.PostAsJsonAsync(Rota(agente), Pedido("whoami"))).EsperarAsync(HttpStatusCode.Accepted);
        var comandoId = criado.GetProperty("id").GetGuid();

        await (await tecnico.PostAsync($"{Rota(agente)}/{comandoId}/cancelamento", null)).EsperarAsync(HttpStatusCode.Accepted);

        Assert.False(await conexao.InvokeAsync<bool>("IniciarComando", comandoId));
    }

    [Fact]
    public async Task Queda_da_conexao_durante_a_execucao_marca_o_comando_como_interrompido()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync();
        var (tecnico, _) = await TecnicoComPermissaoAsync();
        var criado = await (await tecnico.PostAsJsonAsync(Rota(agente), Pedido("ping -t 127.0.0.1"))).EsperarAsync(HttpStatusCode.Accepted);
        var comandoId = criado.GetProperty("id").GetGuid();
        Assert.True(await conexao.InvokeAsync<bool>("IniciarComando", comandoId));

        await conexao.StopAsync();

        await Esperar.AteAsync(async () =>
            (await ObterAsync(tecnico, agente, comandoId)).GetProperty("comando").GetProperty("status").GetString() == "INTERROMPIDO");
    }

    [Fact]
    public async Task Comando_sem_resposta_do_agente_alem_do_timeout_e_encerrado_pelo_servidor()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        await agente.ConectarComTerminalAsync();
        var (tecnico, tecnicoId) = await TecnicoComPermissaoAsync();

        // Comando "esquecido": pedido há 10 min com timeout de 60 s, ainda executando.
        var antigo = Guid.NewGuid();
        using (var escopo = api.Services.CreateScope())
        {
            var banco = escopo.ServiceProvider.GetRequiredService<AppDbContext>();
            banco.ComandosRemotos.Add(new ComandoRemoto
            {
                Id = antigo, DispositivoId = agente.DispositivoId, UsuarioId = tecnicoId, Shell = ShellComando.Cmd,
                Comando = "pause", Motivo = "Teste de expiração", TimeoutSegundos = 60, Status = StatusComando.Executando,
                SolicitadoEm = DateTimeOffset.UtcNow.AddMinutes(-10)
            });
            await banco.SaveChangesAsync();
        }

        // Não trava o computador: o próximo comando é aceito e o antigo fica como interrompido.
        await (await tecnico.PostAsJsonAsync(Rota(agente), Pedido("whoami"))).EsperarAsync(HttpStatusCode.Accepted);

        var comando = (await ObterAsync(tecnico, agente, antigo)).GetProperty("comando");
        Assert.Equal("INTERROMPIDO", comando.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Saida_acima_do_limite_e_truncada_pelo_servidor()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync();
        var (tecnico, _) = await TecnicoComPermissaoAsync();
        var criado = await (await tecnico.PostAsJsonAsync(Rota(agente), Pedido("dir /s C:\\"))).EsperarAsync(HttpStatusCode.Accepted);
        var comandoId = criado.GetProperty("id").GetGuid();
        Assert.True(await conexao.InvokeAsync<bool>("IniciarComando", comandoId));

        var trecho = new string('x', LimitesComando.MaximoCaracteresPorTrecho);
        var trechos = LimitesComando.MaximoCaracteresSaida / trecho.Length + 2;
        for (var i = 0; i < trechos; i++)
        {
            await conexao.InvokeAsync("EnviarSaidaComando", Saida(comandoId, i, "SAIDA", trecho));
        }

        await conexao.InvokeAsync("FinalizarComando", new { comandoId, status = "CONCLUIDO", codigoSaida = 0, saidaTruncada = false });

        var final = await ObterAsync(tecnico, agente, comandoId);
        Assert.True(final.GetProperty("comando").GetProperty("saidaTruncada").GetBoolean());
        Assert.Equal(LimitesComando.MaximoCaracteresSaida,
            final.GetProperty("saidas").EnumerateArray().Sum(s => s.GetProperty("texto").GetString()!.Length));
    }

    // ---------- Agente ----------

    [Fact]
    public async Task Agente_nao_mexe_em_comando_de_outro_computador()
    {
        await using var dono = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        await using var intruso = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        await dono.ConectarComTerminalAsync();
        var conexaoIntruso = await intruso.ConectarComTerminalAsync();
        var (tecnico, _) = await TecnicoComPermissaoAsync();
        var criado = await (await tecnico.PostAsJsonAsync(Rota(dono), Pedido("whoami"))).EsperarAsync(HttpStatusCode.Accepted);
        var comandoId = criado.GetProperty("id").GetGuid();

        await Assert.ThrowsAsync<HubException>(() => conexaoIntruso.InvokeAsync<bool>("IniciarComando", comandoId));
        await Assert.ThrowsAsync<HubException>(() => conexaoIntruso.InvokeAsync("FinalizarComando",
            new { comandoId, status = "CONCLUIDO", codigoSaida = 0, saidaTruncada = false }));

        var comando = (await ObterAsync(tecnico, dono, comandoId)).GetProperty("comando");
        Assert.Equal("PENDENTE", comando.GetProperty("status").GetString());
    }

    [Theory]
    [InlineData("INTERROMPIDO")] // só o servidor decide
    [InlineData("PENDENTE")]
    [InlineData("QUALQUER")]
    public async Task Agente_nao_informa_status_final_invalido(string status)
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync();
        var (tecnico, _) = await TecnicoComPermissaoAsync();
        var criado = await (await tecnico.PostAsJsonAsync(Rota(agente), Pedido("whoami"))).EsperarAsync(HttpStatusCode.Accepted);

        await Assert.ThrowsAsync<HubException>(() => conexao.InvokeAsync("FinalizarComando",
            new { comandoId = criado.GetProperty("id").GetGuid(), status, saidaTruncada = false }));
    }

    // ---------- Validação e limites ----------

    [Fact]
    public async Task Pedido_invalido_responde_400_com_os_campos()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        var problema = await (await tecnico.PostAsJsonAsync(Rota(agente), new
        {
            shell = "CMD",
            comando = new string('a', 8001),
            motivo = "x",
            timeoutSegundos = 601
        })).EsperarAsync(HttpStatusCode.BadRequest);

        Assert.Contains("O comando deve ter no máximo 8000 caracteres.", problema.ErrosDoCampo("comando"));
        Assert.Contains("O motivo deve ter entre 5 e 500 caracteres.", problema.ErrosDoCampo("motivo"));
        Assert.Contains("O tempo limite deve estar entre 5 e 600 segundos.", problema.ErrosDoCampo("timeoutSegundos"));

        // CMD com várias linhas: "cmd /c" ignoraria tudo depois da primeira.
        var multilinha = await (await tecnico.PostAsJsonAsync(Rota(agente), new { shell = "CMD", comando = "echo 1\r\necho 2", motivo = "Teste de linhas" }))
            .EsperarAsync(HttpStatusCode.BadRequest);
        Assert.Contains("uma linha só", multilinha.GetProperty("detail").GetString());

        // Interpretador fora da lista fechada (só POWERSHELL e CMD).
        await (await tecnico.PostAsJsonAsync(Rota(agente), new { shell = "BASH", comando = "ls", motivo = "Teste de shell" }))
            .EsperarAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Excesso_de_comandos_por_minuto_responde_429()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var (tecnico, _) = await TecnicoComPermissaoAsync();

        HttpStatusCode ultimo = default;
        for (var i = 0; i < 31; i++)
        {
            ultimo = (await tecnico.PostAsJsonAsync(Rota(agente), new { })).StatusCode; // inválido, mas conta
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, ultimo);
    }

    // ---------- Apoio ----------

    private static string Rota(AgenteDeTeste agente) => $"/api/dispositivos/{agente.DispositivoId}/comandos";

    private static object Pedido(string comando, string shell = "POWERSHELL") =>
        new { shell, comando, motivo = "Chamado #42: impressora parada" };

    private static object Saida(Guid comandoId, int sequencia, string fluxo, string texto) =>
        new { comandoId, sequencia, fluxo, texto };

    private static Task<T> Receber<T>(HubConnection conexao, string mensagem)
    {
        var recebido = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        conexao.On<T>(mensagem, valor => recebido.TrySetResult(valor));
        return recebido.Task;
    }

    private static async Task FinalizarAsync(HubConnection conexao, Guid comandoId)
    {
        await conexao.InvokeAsync<bool>("IniciarComando", comandoId);
        await conexao.InvokeAsync("FinalizarComando", new { comandoId, status = "CONCLUIDO", codigoSaida = 0, saidaTruncada = false });
    }

    private static async Task<JsonElement> ObterAsync(HttpClient cliente, AgenteDeTeste agente, Guid comandoId, int aPartirDe = 0) =>
        await (await cliente.GetAsync($"{Rota(agente)}/{comandoId}?aPartirDe={aPartirDe}")).EsperarAsync(HttpStatusCode.OK);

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

    private Task<(HttpClient Cliente, int Id)> TecnicoAsync() => UsuarioAsync("TECNICO");

    private async Task<(HttpClient Cliente, int Id)> TecnicoComPermissaoAsync()
    {
        var (cliente, id) = await TecnicoAsync();
        await AlterarPermissaoAsync(id, true);
        return (cliente, id);
    }

    private async Task AlterarPermissaoAsync(int usuarioId, bool permitido)
    {
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        var corpo = await (await admin.PutAsJsonAsync($"/api/usuarios/{usuarioId}/terminal-remoto", new { permitido }))
            .EsperarAsync(HttpStatusCode.OK);
        Assert.Equal(permitido, corpo.GetProperty("terminalRemoto").GetBoolean());
    }
}
