using JpHelpDesk.Api.DTOs.AcessoRemoto;
using JpHelpDesk.Api.DTOs.Common;
using JpHelpDesk.Api.Infrastructure.Authentication;
using JpHelpDesk.Api.Services.Agentes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JpHelpDesk.Api.Controllers;

/// <summary>
/// Histórico de acesso remoto de um computador (Remote Management, Fase 4). A sessão em si é pedida e acompanhada
/// pelo hub <c>/hubs/acesso-remoto</c> (WebSocket), porque precisa da sinalização WebRTC em tempo real.
/// </summary>
[ApiController]
[Route("api/dispositivos/{dispositivoId:guid}/sessoes-remotas")]
[Authorize(Policy = Politicas.Equipe)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public class SessoesRemotasController(ISessaoRemotaService service) : ControllerBase
{
    /// <summary>Sessões do computador, mais recentes primeiro: técnico, motivo, quem respondeu, início, fim e como terminou.</summary>
    /// <response code="200">Página de sessões.</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    [HttpGet]
    [ProducesResponseType<ResultadoPaginado<SessaoRemotaResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ResultadoPaginado<SessaoRemotaResponse>>> Listar(
        Guid dispositivoId, [FromQuery] PaginacaoQuery paginacao, CancellationToken cancellationToken) =>
        Ok(await service.ListarAsync(dispositivoId, paginacao, cancellationToken));
}
