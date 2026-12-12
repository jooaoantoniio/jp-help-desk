using System.Collections.Concurrent;
using System.Text.Json;
using JpHelpDesk.Api.Hubs;
using JpHelpDesk.Api.Tests.Integracao;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace JpHelpDesk.Api.Tests;

/// <summary>
/// O navegador do técnico no hub de acesso remoto: token na query string (como o cliente SignalR do navegador faz no
/// WebSocket) e as mensagens recebidas guardadas para os testes.
/// </summary>
public sealed class TecnicoAcessoRemoto : IAsyncDisposable
{
    private TecnicoAcessoRemoto(HubConnection conexao)
    {
        Conexao = conexao;
        conexao.On<JsonElement>("SessaoAtualizada", s => Atualizacoes.Enqueue(s));
        conexao.On<JsonElement>("Sinal", s => Sinais.Enqueue(s));
    }

    public HubConnection Conexao { get; }
    public ConcurrentQueue<JsonElement> Atualizacoes { get; } = new();
    public ConcurrentQueue<JsonElement> Sinais { get; } = new();

    public static async Task<TecnicoAcessoRemoto> ConectarAsync(ApiFactory api, string email)
    {
        var token = await api.LoginAsync(email);
        var servidor = api.Server;
        var conexao = new HubConnectionBuilder()
            .WithUrl(new Uri(servidor.BaseAddress, $"{AcessoRemotoHub.Rota}?access_token={Uri.EscapeDataString(token)}"), opcoes =>
            {
                opcoes.Transports = HttpTransportType.WebSockets;
                opcoes.SkipNegotiation = true;
                opcoes.HttpMessageHandlerFactory = _ => servidor.CreateHandler();
                opcoes.WebSocketFactory = async (contexto, cancelamento) => await servidor.CreateWebSocketClient().ConnectAsync(contexto.Uri, cancelamento);
            })
            .Build();

        var tecnico = new TecnicoAcessoRemoto(conexao);
        await conexao.StartAsync();
        return tecnico;
    }

    public Task<JsonElement> IniciarAsync(Guid dispositivoId, string motivo = "Chamado #7: tela azul", bool controle = false,
        int? sessaoWindows = null) =>
        Conexao.InvokeAsync<JsonElement>("IniciarSessao", new { dispositivoId, motivo, controle, sessaoWindows });

    /// <summary>Espera uma atualização com o status (e devolve a última delas).</summary>
    public async Task<JsonElement> EsperarStatusAsync(string status)
    {
        await Esperar.AteAsync(() => Task.FromResult(Atualizacoes.Any(a => a.GetProperty("status").GetString() == status)));
        return Atualizacoes.Last(a => a.GetProperty("status").GetString() == status);
    }

    public async ValueTask DisposeAsync() => await Conexao.DisposeAsync();
}
