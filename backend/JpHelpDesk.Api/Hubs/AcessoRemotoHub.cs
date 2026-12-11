using System.ComponentModel.DataAnnotations;
using JpHelpDesk.Api.DTOs.AcessoRemoto;
using JpHelpDesk.Api.Exceptions;
using JpHelpDesk.Api.Infrastructure.Authentication;
using JpHelpDesk.Api.Services.Agentes;
using JpHelpDesk.Api.Services.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace JpHelpDesk.Api.Hubs;

/// <summary>
/// Canal do navegador do técnico para o acesso remoto (Fase 4): pedir a sessão, trocar a sinalização WebRTC com o
/// agente e encerrar. Só ADMIN/TECNICO (token de usuário). O vídeo não passa por aqui: vai direto do agente para o
/// navegador (DTLS-SRTP), ou pelo TURN.
/// </summary>
/// <remarks>
/// Mensagens para o navegador: <see cref="SessaoRemotaService.MensagemSessaoAtualizada"/> (situação da sessão) e
/// <see cref="SessaoRemotaService.MensagemSinal"/> (oferta e candidatos do agente). Uma sessão pertence à conexão que a
/// pediu: fechar a aba encerra a sessão.
/// </remarks>
[Authorize(Policy = Politicas.Equipe)]
public class AcessoRemotoHub(ISessaoRemotaService service) : Hub
{
    public const string Rota = "/hubs/acesso-remoto";

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        await service.InterromperDaConexaoAsync(Context.ConnectionId, CancellationToken.None);
        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>Pede acesso à tela do computador (o usuário da máquina precisa permitir).</summary>
    public Task<SessaoRemotaIniciadaResponse> IniciarSessao(IniciarSessaoRemotaRequest request)
    {
        Validar(request);
        return Traduzir(() => service.IniciarAsync(UsuarioId(), request, Context.ConnectionId, Ip(), Context.ConnectionAborted));
    }

    /// <summary>Resposta SDP ou candidato ICE do navegador.</summary>
    public Task EnviarSinal(SinalSessaoRequest sinal)
    {
        Validar(sinal);
        return Traduzir(async () =>
        {
            await service.EnviarSinalDoTecnicoAsync(UsuarioId(), Context.ConnectionId, sinal, Context.ConnectionAborted);
            return true;
        });
    }

    public Task EncerrarSessao(Guid sessaoId) =>
        Traduzir(async () =>
        {
            await service.EncerrarPeloTecnicoAsync(UsuarioId(), Context.ConnectionId, sessaoId, Ip(), Context.ConnectionAborted);
            return true;
        });

    private int UsuarioId() => int.Parse(Context.User!.FindFirst(JwtTokenService.Claims.Id)!.Value);

    private string? Ip() => Context.GetHttpContext()?.Connection.RemoteIpAddress?.ToString();

    /// <summary>
    /// O SignalR só entrega ao cliente a mensagem de <see cref="HubException"/> (as demais viram um erro genérico):
    /// as regras de negócio viram HubException com o texto em português.
    /// </summary>
    private static async Task<T> Traduzir<T>(Func<Task<T>> acao)
    {
        try
        {
            return await acao();
        }
        catch (AppException e)
        {
            throw new HubException(e.Message);
        }
    }

    private static void Validar(object dados)
    {
        var erros = new List<ValidationResult>();
        if (!Validator.TryValidateObject(dados, new ValidationContext(dados), erros, validateAllProperties: true))
        {
            throw new HubException(string.Join(" ", erros.Select(e => e.ErrorMessage)));
        }
    }
}
