using JpHelpDesk.Api.DTOs.Agentes;
using JpHelpDesk.Api.Infrastructure.Authentication;
using JpHelpDesk.Api.Services.Agentes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace JpHelpDesk.Api.Controllers;

/// <summary>
/// Recebimento do inventário enviado pelo Windows Agent. Separado do AgentesController de propósito:
/// aquele é [AllowAnonymous] na classe, e no ASP.NET isso anula qualquer [Authorize] nos métodos.
/// Aqui só entra token de agente (o mesmo do canal WSS) — token de usuário recebe 401/403.
/// </summary>
[ApiController]
[Authorize(Policy = Politicas.Agente)]
[EnableRateLimiting(AuthenticationExtensions.PoliticaLimiteAgente)]
[Route("api/agentes/inventario")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
public class AgenteInventarioController(IInventarioService service) : ControllerBase
{
    /// <summary>Tamanho máximo do corpo: ~3000 programas com folga.</summary>
    public const int TamanhoMaximoCorpo = 2 * 1024 * 1024;

    /// <summary>Grava o inventário do dispositivo autenticado (substitui o anterior).</summary>
    /// <response code="204">Inventário gravado.</response>
    /// <response code="400">Dados inválidos.</response>
    /// <response code="409">Outro inventário do mesmo dispositivo estava sendo gravado.</response>
    /// <response code="413">Corpo maior que 2 MB.</response>
    [HttpPost]
    [RequestSizeLimit(TamanhoMaximoCorpo)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Registrar(InventarioRequest request, CancellationToken cancellationToken)
    {
        // O dispositivo vem do token (assinado pelo servidor), nunca do corpo: um agente não grava o inventário de outro.
        var dispositivoId = Guid.Parse(User.FindFirst(AgenteTokenService.Claims.DispositivoId)!.Value);
        await service.RegistrarAsync(dispositivoId, request, cancellationToken);
        return NoContent();
    }
}
