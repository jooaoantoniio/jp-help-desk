using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Identidade;

namespace HelpDesk.Agent.Communication;

/// <summary>
/// Endpoints HTTPS do agente: registro (uma vez) e autenticação por desafio-resposta (a cada conexão).
/// </summary>
/// <param name="http">HttpClient com BaseAddress = endereço do servidor (validado por ValidadorServidor).</param>
public sealed class ClienteApiAgente(HttpClient http)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<Guid> RegistrarAsync(string tokenRegistro, IChaveAgente chave, IdentificacaoAgente identificacao, CancellationToken ct)
    {
        var corpo = RegistroAgenteRequest.Criar(tokenRegistro, chave.ChavePublica, identificacao);
        using var resposta = await http.PostAsJsonAsync(ProtocoloAgente.RotaRegistro, corpo, Json, ct);

        if (resposta.IsSuccessStatusCode)
        {
            return (await LerAsync<RegistroAgenteResponse>(resposta, ct)).DispositivoId;
        }

        var detalhe = await DetalheAsync(resposta, ct);
        throw resposta.StatusCode switch
        {
            HttpStatusCode.Unauthorized => new TokenRegistroRecusadoException(detalhe),
            HttpStatusCode.Conflict => new ChaveJaRegistradaException(detalhe),
            HttpStatusCode.BadRequest => new DadosRecusadosException(detalhe),
            _ => new FalhaTemporariaException($"Registro falhou com HTTP {(int)resposta.StatusCode}: {detalhe}")
        };
    }

    /// <summary>Desafio → assinatura com a chave privada → token de acesso ao hub.</summary>
    public async Task<AutenticacaoAgenteResponse> AutenticarAsync(Guid dispositivoId, IChaveAgente chave, CancellationToken ct)
    {
        using var respostaDesafio = await http.PostAsJsonAsync(ProtocoloAgente.RotaDesafio, new DesafioAgenteRequest(dispositivoId), Json, ct);
        if (!respostaDesafio.IsSuccessStatusCode)
        {
            throw new FalhaTemporariaException(
                $"Desafio falhou com HTTP {(int)respostaDesafio.StatusCode}: {await DetalheAsync(respostaDesafio, ct)}");
        }

        var desafio = (await LerAsync<DesafioAgenteResponse>(respostaDesafio, ct)).Desafio;
        var assinatura = Convert.ToBase64String(chave.Assinar(ProtocoloAgente.MensagemDesafio(dispositivoId, desafio)));

        using var resposta = await http.PostAsJsonAsync(ProtocoloAgente.RotaAutenticar,
            new AutenticacaoAgenteRequest(dispositivoId, desafio, assinatura), Json, ct);

        if (resposta.IsSuccessStatusCode)
        {
            return await LerAsync<AutenticacaoAgenteResponse>(resposta, ct);
        }

        var detalhe = await DetalheAsync(resposta, ct);
        throw resposta.StatusCode switch
        {
            HttpStatusCode.Forbidden => new DispositivoRevogadoException(detalhe),
            HttpStatusCode.Unauthorized => new AutenticacaoRecusadaException(detalhe),
            _ => new FalhaTemporariaException($"Autenticação falhou com HTTP {(int)resposta.StatusCode}: {detalhe}")
        };
    }

    /// <summary>Envia o inventário (POST com o token de agente — o mesmo usado no canal WSS).</summary>
    public async Task EnviarInventarioAsync(string tokenAcesso, InventarioAgente inventario, CancellationToken ct)
    {
        using var requisicao = new HttpRequestMessage(HttpMethod.Post, ProtocoloAgente.RotaInventario)
        {
            Content = JsonContent.Create(inventario, options: Json)
        };
        requisicao.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tokenAcesso);

        using var resposta = await http.SendAsync(requisicao, ct);
        if (resposta.IsSuccessStatusCode)
        {
            return;
        }

        var detalhe = await DetalheAsync(resposta, ct);
        throw resposta.StatusCode switch
        {
            HttpStatusCode.Forbidden => new DispositivoRevogadoException(detalhe),
            HttpStatusCode.Unauthorized => new AutenticacaoRecusadaException(detalhe),
            HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge => new DadosRecusadosException(detalhe),
            _ => new FalhaTemporariaException($"Envio do inventário falhou com HTTP {(int)resposta.StatusCode}: {detalhe}")
        };
    }

    private static async Task<T> LerAsync<T>(HttpResponseMessage resposta, CancellationToken ct) =>
        await resposta.Content.ReadFromJsonAsync<T>(Json, ct)
            ?? throw new FalhaTemporariaException($"Resposta vazia do servidor ({typeof(T).Name}).");

    /// <summary>Campo "detail" do ProblemDetails, ou o status HTTP se o corpo não for JSON.</summary>
    private static async Task<string> DetalheAsync(HttpResponseMessage resposta, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(await resposta.Content.ReadAsStringAsync(ct));
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("detail", out var detalhe)
                && detalhe.ValueKind == JsonValueKind.String)
            {
                return detalhe.GetString()!;
            }
        }
        catch (JsonException)
        {
        }

        return $"HTTP {(int)resposta.StatusCode} {resposta.ReasonPhrase}";
    }
}
