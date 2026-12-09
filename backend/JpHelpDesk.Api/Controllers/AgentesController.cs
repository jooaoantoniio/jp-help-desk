using JpHelpDesk.Api.DTOs.Agentes;
using JpHelpDesk.Api.Infrastructure.Authentication;
using JpHelpDesk.Api.Services.Agentes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace JpHelpDesk.Api.Controllers;

/// <summary>
/// Endpoints usados pelo Windows Agent (não pelo navegador): registro da instalação e obtenção do token
/// para o canal WSS. São anônimos porque o agente ainda não tem token — a proteção vem do token de
/// instalação (registro) e da assinatura com a chave privada do agente (autenticação).
/// </summary>
[ApiController]
[AllowAnonymous]
[EnableRateLimiting(AuthenticationExtensions.PoliticaLimiteAgente)]
[Route("api/agentes")]
[ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
public class AgentesController(IAgenteService agenteService) : ControllerBase
{
    /// <summary>
    /// Registra uma nova instalação do agente usando um token de instalação.
    /// </summary>
    /// <response code="201">Dispositivo registrado: o agente deve guardar o ID.</response>
    /// <response code="401">Token de instalação inválido, expirado ou esgotado.</response>
    /// <response code="409">A chave pública já pertence a outro dispositivo.</response>
    [HttpPost("registro")]
    [ProducesResponseType<RegistroAgenteResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RegistroAgenteResponse>> Registrar(RegistroAgenteRequest request, CancellationToken cancellationToken)
    {
        var resposta = await agenteService.RegistrarAsync(request, Ip(), cancellationToken);
        return Created($"/api/dispositivos/{resposta.DispositivoId}", resposta);
    }

    /// <summary>
    /// Emite um desafio de uso único (60 s) que o agente deve assinar com sua chave privada.
    /// </summary>
    /// <response code="200">Desafio emitido.</response>
    [HttpPost("desafio")]
    [ProducesResponseType<DesafioAgenteResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<DesafioAgenteResponse>> Desafio(DesafioAgenteRequest request, CancellationToken cancellationToken)
    {
        return Ok(await agenteService.CriarDesafioAsync(request.DispositivoId!.Value, cancellationToken));
    }

    /// <summary>
    /// Troca o desafio assinado por um token de acesso de 15 minutos para o hub WSS.
    /// </summary>
    /// <response code="200">Agente autenticado.</response>
    /// <response code="401">Desafio inválido/expirado ou assinatura incorreta.</response>
    /// <response code="403">Dispositivo revogado pelo administrador.</response>
    [HttpPost("autenticar")]
    [ProducesResponseType<AutenticacaoAgenteResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<AutenticacaoAgenteResponse>> Autenticar(AutenticacaoAgenteRequest request, CancellationToken cancellationToken)
    {
        return Ok(await agenteService.AutenticarAsync(request, Ip(), cancellationToken));
    }

    private string? Ip() => HttpContext.Connection.RemoteIpAddress?.ToString();
}
