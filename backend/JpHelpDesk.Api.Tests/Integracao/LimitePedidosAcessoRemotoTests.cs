using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace JpHelpDesk.Api.Tests.Integracao;

/// <summary>
/// ADR-021: limite de pedidos de acesso remoto pelo hub do técnico. Usa uma instância própria da API com limites baixos
/// (3 por minuto, 2 por computador) sobre o mesmo banco, e técnicos novos, para a contagem não se misturar com os
/// pedidos dos outros testes.
/// </summary>
public class LimitePedidosAcessoRemotoTests : IAsyncLifetime
{
    private readonly ApiComLimiteBaixo _api = new();

    public ValueTask InitializeAsync() => _api.InitializeAsync();

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task Terceiro_pedido_ao_mesmo_computador_e_barrado_mesmo_depois_das_recusas()
    {
        var (_, email) = await _api.CriarUsuarioAsync("TECNICO");
        await using var agente = new AgenteDeTeste(_api);
        var conexao = await ConectarAsync(agente);
        await using var tecnico = await TecnicoAcessoRemoto.ConectarAsync(_api, email);

        for (var i = 0; i < 2; i++)
        {
            var sessaoId = (await tecnico.IniciarAsync(agente.DispositivoId)).GetProperty("sessao").GetProperty("id").GetGuid();
            await conexao.InvokeAsync("AtualizarSessaoRemota",
                new { sessaoId, status = "RECUSADA", mensagem = "O usuário negou.", usuarioLocal = @"EMPRESA\joao", controleRetirado = false });
        }

        var barrado = await Assert.ThrowsAsync<HubException>(() => tecnico.IniciarAsync(agente.DispositivoId));
        Assert.Contains("Você já pediu acesso a este computador 2 vezes nos últimos 10 minutos", barrado.Message);
        Assert.Matches(@"tente de novo em \d+ min\.", barrado.Message);

        // O pedido barrado não virou sessão: o histórico do computador tem só os 2.
        var admin = await _api.ClienteComoAsync(ApiFactory.Admin);
        var historico = await admin.GetFromJsonAsync<JsonElement>($"/api/dispositivos/{agente.DispositivoId}/sessoes-remotas");
        Assert.Equal(2, historico.GetProperty("totalItens").GetInt32());

        // O limite é do técnico: outro técnico ainda pode pedir a este computador.
        var (_, outroEmail) = await _api.CriarUsuarioAsync("TECNICO");
        await using var outro = await TecnicoAcessoRemoto.ConectarAsync(_api, outroEmail);
        await outro.IniciarAsync(agente.DispositivoId);
    }

    [Fact]
    public async Task Quarto_pedido_no_minuto_e_barrado_e_pedido_que_nao_virou_sessao_nao_conta()
    {
        var (_, email) = await _api.CriarUsuarioAsync("TECNICO");
        await using var tecnico = await TecnicoAcessoRemoto.ConectarAsync(_api, email);

        // Computador offline: recusado antes de abrir janela na tela, então não conta para o limite.
        await using var desligado = await new AgenteDeTeste(_api).RegistrarComTokenNovoAsync();
        for (var i = 0; i < 4; i++)
        {
            var offline = await Assert.ThrowsAsync<HubException>(() => tecnico.IniciarAsync(desligado.DispositivoId));
            Assert.Contains("offline", offline.Message);
        }

        var agentes = new List<AgenteDeTeste>();
        try
        {
            for (var i = 0; i < 4; i++)
            {
                var agente = new AgenteDeTeste(_api);
                agentes.Add(agente);
                await ConectarAsync(agente);
            }

            for (var i = 0; i < 3; i++)
            {
                await tecnico.IniciarAsync(agentes[i].DispositivoId);
            }

            var barrado = await Assert.ThrowsAsync<HubException>(() => tecnico.IniciarAsync(agentes[3].DispositivoId));
            Assert.Contains("Muitos pedidos de acesso remoto no último minuto (3 no máximo)", barrado.Message);
            Assert.Matches(@"Tente de novo em \d+ s\.", barrado.Message);
        }
        finally
        {
            foreach (var agente in agentes)
            {
                await agente.DisposeAsync();
            }
        }
    }

    /// <summary>Registra, conecta o agente e espera o servidor considerá-lo online.</summary>
    private static async Task<HubConnection> ConectarAsync(AgenteDeTeste agente)
    {
        await agente.RegistrarComTokenNovoAsync();
        var conexao = await agente.ConectarComTerminalAsync(liberado: false);
        await Esperar.AteAsync(async () => (await agente.ObterComoEquipeAsync()).GetProperty("online").GetBoolean());
        return conexao;
    }

    private sealed class ApiComLimiteBaixo : ApiFactory
    {
        protected override int PedidosAcessoRemotoPorMinuto => 3;
        protected override int PedidosAcessoRemotoPorComputador => 2;
        protected override bool PrepararBanco => false;
    }
}
