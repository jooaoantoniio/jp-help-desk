using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using JpHelpDesk.Api.Hubs;
using JpHelpDesk.Api.Services.Agentes;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace JpHelpDesk.Api.Tests;

/// <summary>
/// Simula um Windows Agent nos testes: tem seu próprio par de chaves ECDSA P-256 e usa os mesmos
/// endpoints e o mesmo hub que o agente real.
/// </summary>
public sealed class AgenteDeTeste(ApiFactory api) : IAsyncDisposable
{
    public ECDsa Chave { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public Guid DispositivoId { get; private set; }
    public string Hostname { get; } = $"PC-TESTE-{Guid.NewGuid():N}"[..20];

    private readonly List<HubConnection> _conexoes = [];

    /// <summary>Cria um token de instalação como ADMIN e devolve o valor.</summary>
    public static async Task<string> CriarTokenRegistroAsync(ApiFactory api, int usosMaximos = 1)
    {
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        var corpo = await (await admin.PostAsJsonAsync("/api/dispositivos/tokens-registro",
            new { descricao = "Token de teste", validadeHoras = 1, usosMaximos })).EsperarAsync(HttpStatusCode.Created);
        return corpo.GetProperty("token").GetString()!;
    }

    public object DadosRegistro(string token, byte[]? chavePublica = null) => new
    {
        tokenRegistro = token,
        chavePublica = Convert.ToBase64String(chavePublica ?? Chave.ExportSubjectPublicKeyInfo()),
        hostname = Hostname,
        dominio = "empresa.local",
        sistemaOperacional = "Microsoft Windows Server 2022 Datacenter",
        versaoSistema = "10.0.20348",
        tipoInstalacao = "Server Core",
        arquitetura = "X64",
        versaoAgente = "1.0.0-teste"
    };

    public Task<HttpResponseMessage> RegistrarAsync(string token) =>
        api.CreateClient().PostAsJsonAsync("/api/agentes/registro", DadosRegistro(token));

    /// <summary>Registra com um token novo e guarda o ID do dispositivo.</summary>
    public async Task<AgenteDeTeste> RegistrarComTokenNovoAsync()
    {
        var corpo = await (await RegistrarAsync(await CriarTokenRegistroAsync(api))).EsperarAsync(HttpStatusCode.Created);
        DispositivoId = corpo.GetProperty("dispositivoId").GetGuid();
        return this;
    }

    public async Task<string> ObterDesafioAsync()
    {
        var corpo = await (await api.CreateClient().PostAsJsonAsync("/api/agentes/desafio", new { dispositivoId = DispositivoId }))
            .EsperarAsync(HttpStatusCode.OK);
        return corpo.GetProperty("desafio").GetString()!;
    }

    public string Assinar(string desafio) =>
        Convert.ToBase64String(Chave.SignData(ChavePublicaAgente.MensagemDesafio(DispositivoId, desafio), HashAlgorithmName.SHA256));

    public Task<HttpResponseMessage> AutenticarAsync(string desafio, string assinatura) =>
        api.CreateClient().PostAsJsonAsync("/api/agentes/autenticar", new { dispositivoId = DispositivoId, desafio, assinatura });

    /// <summary>Fluxo completo desafio → assinatura → token.</summary>
    public async Task<string> ObterTokenAsync()
    {
        var desafio = await ObterDesafioAsync();
        var corpo = await (await AutenticarAsync(desafio, Assinar(desafio))).EsperarAsync(HttpStatusCode.OK);
        return corpo.GetProperty("token").GetString()!;
    }

    /// <summary>Abre o canal WSS (SignalR só por WebSocket, como o agente real) com o token informado.</summary>
    public async Task<HubConnection> ConectarAsync(string token)
    {
        var servidor = api.Server;
        var conexao = new HubConnectionBuilder()
            .WithUrl(new Uri(servidor.BaseAddress, AgentesHub.Rota), opcoes =>
            {
                opcoes.Transports = HttpTransportType.WebSockets;
                opcoes.SkipNegotiation = true;
                opcoes.AccessTokenProvider = () => Task.FromResult<string?>(token);
                opcoes.HttpMessageHandlerFactory = _ => servidor.CreateHandler();
                opcoes.WebSocketFactory = async (contexto, cancelamento) =>
                {
                    var cliente = servidor.CreateWebSocketClient();
                    cliente.ConfigureRequest = requisicao => requisicao.Headers.Authorization = $"Bearer {token}";
                    return await cliente.ConnectAsync(contexto.Uri, cancelamento);
                };
            })
            .Build();

        _conexoes.Add(conexao);
        await conexao.StartAsync();
        return conexao;
    }

    /// <summary>
    /// Conecta e informa a identificação com o terminal remoto liberado (ou não) na máquina, como o agente real
    /// faz a cada conexão. Espera o servidor gravar.
    /// </summary>
    public async Task<HubConnection> ConectarComTerminalAsync(
        bool liberado = true, bool acessoNaoAssistido = false, object[]? sessoes = null, bool gerenciamentoRemoto = false,
        bool transferenciaArquivos = false)
    {
        var conexao = await ConectarAsync(await ObterTokenAsync());
        await conexao.InvokeAsync("AtualizarIdentificacao", new
        {
            hostname = Hostname,
            dominio = "empresa.local",
            sistemaOperacional = "Microsoft Windows Server 2022 Datacenter",
            versaoSistema = "10.0.20348",
            tipoInstalacao = "Server Core",
            arquitetura = "X64",
            versaoAgente = "1.0.0-teste",
            terminalRemoto = liberado,
            acessoNaoAssistido,
            sessoes,
            gerenciamentoRemoto,
            transferenciaArquivos
        });
        return conexao;
    }

    /// <summary>Dispositivo como a equipe o vê no HelpDesk Web.</summary>
    public async Task<JsonElement> ObterComoEquipeAsync()
    {
        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);
        return await (await tecnico.GetAsync($"/api/dispositivos/{DispositivoId}")).EsperarAsync(HttpStatusCode.OK);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var conexao in _conexoes)
        {
            await conexao.DisposeAsync();
        }

        Chave.Dispose();
    }
}
