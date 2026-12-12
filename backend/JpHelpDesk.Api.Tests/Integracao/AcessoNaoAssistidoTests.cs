using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace JpHelpDesk.Api.Tests.Integracao;

/// <summary>
/// Remote Management, Fase 4 (parte 4a): acesso remoto não assistido (ADR-018). Duas chaves: a permissão do técnico,
/// dada por um ADMIN, e a trava local no computador, informada pelo agente. Sem pergunta ao usuário; a barra é do agente.
/// </summary>
public class AcessoNaoAssistidoTests(ApiFactory api)
{
    private sealed record Agente(AgenteDeTeste Teste, HubConnection Conexao, ConcurrentQueue<JsonElement> Pedidos, ConcurrentQueue<Guid> Encerramentos)
    {
        public Task AtualizarAsync(Guid sessaoId, string status, string? mensagem = null) =>
            Conexao.InvokeAsync("AtualizarSessaoRemota", new { sessaoId, status, mensagem, usuarioLocal = @"EMPRESA\joao" });
    }

    private async Task<Agente> AgenteAsync(bool travaLiberada)
    {
        var teste = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var conexao = await teste.ConectarComTerminalAsync(liberado: false, acessoNaoAssistido: travaLiberada);
        var agente = new Agente(teste, conexao, new(), new());
        conexao.On<JsonElement>("IniciarSessaoRemota", p => agente.Pedidos.Enqueue(p));
        conexao.On<Guid>("EncerrarSessaoRemota", id => agente.Encerramentos.Enqueue(id));
        await Esperar.AteAsync(async () => (await teste.ObterComoEquipeAsync()).GetProperty("online").GetBoolean());
        return agente;
    }

    private async Task<(int Id, string Email)> TecnicoAsync(bool permitido)
    {
        var (id, email) = await api.CriarUsuarioAsync("TECNICO");
        if (permitido)
        {
            await AlterarAsync(id, true, HttpStatusCode.OK);
        }
        return (id, email);
    }

    private async Task<JsonElement> AlterarAsync(int usuarioId, bool permitido, HttpStatusCode esperado, string? como = null)
    {
        var cliente = await api.ClienteComoAsync(como ?? ApiFactory.Admin);
        return await (await cliente.PutAsJsonAsync($"/api/usuarios/{usuarioId}/acesso-nao-assistido", new { permitido })).EsperarAsync(esperado);
    }

    private Task<JsonElement> PedirAsync(TecnicoAcessoRemoto tecnico, Guid dispositivoId) =>
        tecnico.Conexao.InvokeAsync<JsonElement>("IniciarSessao", new { dispositivoId, motivo = "Servidor sem ninguém na tela", controle = true, naoAssistido = true });

    private async Task<List<JsonElement>> AuditoriaAsync(Guid? dispositivoId = null)
    {
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        var filtro = dispositivoId is null ? "" : $"dispositivoId={dispositivoId}&";
        var corpo = await admin.GetFromJsonAsync<JsonElement>($"/api/dispositivos/auditoria?{filtro}tamanhoPagina=50");
        return [.. corpo.GetProperty("itens").EnumerateArray()];
    }

    // ---------- Permissão ----------

    [Fact]
    public async Task Admin_concede_e_retira_a_permissao_com_auditoria_e_so_para_admin_ou_tecnico()
    {
        var (id, email) = await TecnicoAsync(permitido: false);

        Assert.True((await AlterarAsync(id, true, HttpStatusCode.OK)).GetProperty("acessoNaoAssistido").GetBoolean());
        Assert.False((await AlterarAsync(id, false, HttpStatusCode.OK)).GetProperty("acessoNaoAssistido").GetBoolean());

        var (usuarioId, _) = await api.CriarUsuarioAsync("USUARIO");
        await AlterarAsync(usuarioId, true, HttpStatusCode.BadRequest);
        await AlterarAsync(id, true, HttpStatusCode.Forbidden, como: email); // técnico não se dá a permissão

        var acoes = (await AuditoriaAsync()).Select(e => (e.GetProperty("acao").GetString(), e.GetProperty("detalhes").GetString())).ToList();
        Assert.Contains(acoes, a => a.Item1 == "PERMISSAO_ACESSO_NAO_ASSISTIDO_CONCEDIDA" && a.Item2!.Contains(email));
        Assert.Contains(acoes, a => a.Item1 == "PERMISSAO_ACESSO_NAO_ASSISTIDO_REVOGADA" && a.Item2!.Contains(email));
    }

    [Fact]
    public async Task Rebaixar_para_usuario_retira_a_permissao()
    {
        var (id, _) = await TecnicoAsync(permitido: true);
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        var atual = await (await admin.GetAsync($"/api/usuarios/{id}")).EsperarAsync(HttpStatusCode.OK);

        var alterado = await (await admin.PutAsJsonAsync($"/api/usuarios/{id}", new
        {
            nome = atual.GetProperty("nome").GetString(),
            email = atual.GetProperty("email").GetString(),
            perfil = "USUARIO"
        })).EsperarAsync(HttpStatusCode.OK);

        Assert.False(alterado.GetProperty("acessoNaoAssistido").GetBoolean());
    }

    // ---------- As duas chaves ----------

    [Fact]
    public async Task Sem_a_permissao_ou_sem_a_trava_local_o_pedido_e_recusado_e_nada_chega_ao_agente()
    {
        var liberado = await AgenteAsync(travaLiberada: true);
        var travado = await AgenteAsync(travaLiberada: false);
        await using var _1 = liberado.Teste;
        await using var _2 = travado.Teste;
        Assert.True((await liberado.Teste.ObterComoEquipeAsync()).GetProperty("acessoNaoAssistidoHabilitado").GetBoolean());
        Assert.False((await travado.Teste.ObterComoEquipeAsync()).GetProperty("acessoNaoAssistidoHabilitado").GetBoolean());

        var (_, semPermissao) = await TecnicoAsync(permitido: false);
        await using (var tecnico = await TecnicoAcessoRemoto.ConectarAsync(api, semPermissao))
        {
            var erro = await Assert.ThrowsAsync<HubException>(() => PedirAsync(tecnico, liberado.Teste.DispositivoId));
            Assert.Contains("Acesso não assistido", erro.Message);
        }

        var (_, comPermissao) = await TecnicoAsync(permitido: true);
        await using (var tecnico = await TecnicoAcessoRemoto.ConectarAsync(api, comPermissao))
        {
            var erro = await Assert.ThrowsAsync<HubException>(() => PedirAsync(tecnico, travado.Teste.DispositivoId));
            Assert.Contains("trava local", erro.Message);

            // O pedido assistido continua valendo no computador travado.
            await tecnico.IniciarAsync(travado.Teste.DispositivoId);
        }

        await Esperar.AteAsync(() => Task.FromResult(!travado.Pedidos.IsEmpty));
        Assert.False(travado.Pedidos.Single().GetProperty("naoAssistido").GetBoolean());
        Assert.Empty(liberado.Pedidos);
    }

    // ---------- Fluxo ----------

    [Fact]
    public async Task Com_as_duas_chaves_o_agente_recebe_o_pedido_sem_aceite_e_tudo_fica_na_auditoria()
    {
        var agente = await AgenteAsync(travaLiberada: true);
        await using var _ = agente.Teste;
        var (_, email) = await TecnicoAsync(permitido: true);
        await using var tecnico = await TecnicoAcessoRemoto.ConectarAsync(api, email);

        var iniciada = await PedirAsync(tecnico, agente.Teste.DispositivoId);
        var sessaoId = iniciada.GetProperty("sessao").GetProperty("id").GetGuid();
        Assert.Equal("NAO_ASSISTIDO", iniciada.GetProperty("sessao").GetProperty("modo").GetString());

        await Esperar.AteAsync(() => Task.FromResult(!agente.Pedidos.IsEmpty));
        var pedido = agente.Pedidos.Single();
        Assert.True(pedido.GetProperty("naoAssistido").GetBoolean());
        Assert.True(pedido.GetProperty("controle").GetBoolean());

        await agente.AtualizarAsync(sessaoId, "CONECTANDO"); // sem AGUARDANDO_ACEITE
        var conectando = await tecnico.EsperarStatusAsync("CONECTANDO");
        Assert.Equal(JsonValueKind.Null, conectando.GetProperty("aceitaEm").ValueKind); // ninguém aceitou
        await agente.AtualizarAsync(sessaoId, "ATIVA");
        await tecnico.EsperarStatusAsync("ATIVA");

        var auditoria = await AuditoriaAsync(agente.Teste.DispositivoId);
        Assert.Contains("NÃO ASSISTIDO", auditoria.Single(e => e.GetProperty("acao").GetString() == "SESSAO_REMOTA_SOLICITADA").GetProperty("detalhes").GetString());
        Assert.Contains(@"Na tela: EMPRESA\joao", auditoria.Single(e => e.GetProperty("acao").GetString() == "SESSAO_REMOTA_INICIADA_SEM_ACEITE").GetProperty("detalhes").GetString());
        Assert.DoesNotContain(auditoria, e => e.GetProperty("acao").GetString() == "SESSAO_REMOTA_ACEITA");
    }

    [Fact]
    public async Task Retirar_a_permissao_encerra_na_hora_a_sessao_nao_assistida_em_andamento()
    {
        var agente = await AgenteAsync(travaLiberada: true);
        await using var _ = agente.Teste;
        var (id, email) = await TecnicoAsync(permitido: true);
        await using var tecnico = await TecnicoAcessoRemoto.ConectarAsync(api, email);
        var sessaoId = (await PedirAsync(tecnico, agente.Teste.DispositivoId)).GetProperty("sessao").GetProperty("id").GetGuid();
        await agente.AtualizarAsync(sessaoId, "CONECTANDO");
        await agente.AtualizarAsync(sessaoId, "ATIVA");
        await tecnico.EsperarStatusAsync("ATIVA");

        await AlterarAsync(id, false, HttpStatusCode.OK);

        var encerrada = await tecnico.EsperarStatusAsync("ENCERRADA");
        Assert.Contains("retirou a permissão de acesso não assistido", encerrada.GetProperty("mensagem").GetString());
        await Esperar.AteAsync(() => Task.FromResult(agente.Encerramentos.Contains(sessaoId)));

        // E não consegue pedir de novo.
        var erro = await Assert.ThrowsAsync<HubException>(() => PedirAsync(tecnico, agente.Teste.DispositivoId));
        Assert.Contains("Acesso não assistido", erro.Message);
    }
}
