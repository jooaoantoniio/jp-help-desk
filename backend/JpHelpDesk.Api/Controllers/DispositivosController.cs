using JpHelpDesk.Api.DTOs.Common;
using JpHelpDesk.Api.DTOs.Dispositivos;
using JpHelpDesk.Api.Infrastructure.Authentication;
using JpHelpDesk.Api.Services.Agentes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JpHelpDesk.Api.Controllers;

/// <summary>
/// Remote Management: computadores com o Windows Agent. Leitura para a equipe (ADMIN/TECNICO);
/// revogação, tokens de instalação e auditoria somente ADMIN.
/// </summary>
[ApiController]
[Route("api/dispositivos")]
[Authorize(Policy = Politicas.Equipe)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public class DispositivosController(IDispositivoService service, IAuditoriaService auditoria) : ControllerBase
{
    /// <summary>Lista os dispositivos com status online/offline.</summary>
    /// <response code="200">Página de dispositivos.</response>
    [HttpGet]
    [ProducesResponseType<ResultadoPaginado<DispositivoResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ResultadoPaginado<DispositivoResponse>>> Listar([FromQuery] DispositivoQuery query, CancellationToken cancellationToken)
    {
        return Ok(await service.ListarAsync(query, cancellationToken));
    }

    /// <summary>Totais de dispositivos em uso, online e offline.</summary>
    /// <response code="200">Resumo.</response>
    [HttpGet("resumo")]
    [ProducesResponseType<ResumoDispositivosResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ResumoDispositivosResponse>> Resumo(CancellationToken cancellationToken)
    {
        return Ok(await service.ObterResumoAsync(cancellationToken));
    }

    /// <summary>Obtém um dispositivo.</summary>
    /// <response code="200">Dispositivo encontrado.</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<DispositivoResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DispositivoResponse>> ObterPorId(Guid id, CancellationToken cancellationToken)
    {
        return Ok(await service.ObterPorIdAsync(id, cancellationToken));
    }

    /// <summary>Avisos e erros enviados pelo agente (mais recentes primeiro).</summary>
    /// <response code="200">Página de logs.</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    [HttpGet("{id:guid}/logs")]
    [ProducesResponseType<ResultadoPaginado<LogAgenteResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ResultadoPaginado<LogAgenteResponse>>> Logs(Guid id, [FromQuery] PaginacaoQuery paginacao, CancellationToken cancellationToken)
    {
        return Ok(await service.ListarLogsAsync(id, paginacao, cancellationToken));
    }

    /// <summary>
    /// Revoga o dispositivo: a conexão WSS é encerrada e o agente não consegue mais se autenticar.
    /// Para voltar a usar o computador, reinstale o agente com um novo token.
    /// </summary>
    /// <response code="204">Dispositivo revogado.</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    [HttpDelete("{id:guid}")]
    [Authorize(Policy = Politicas.Admin)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Revogar(Guid id, CancellationToken cancellationToken)
    {
        await service.RevogarAsync(id, Ip(), cancellationToken);
        return NoContent();
    }

    /// <summary>Tokens de instalação do agente (os 100 mais recentes).</summary>
    /// <response code="200">Lista de tokens (sem o valor, que só aparece na criação).</response>
    [HttpGet("tokens-registro")]
    [Authorize(Policy = Politicas.Admin)]
    [ProducesResponseType<IReadOnlyList<TokenRegistroResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<TokenRegistroResponse>>> ListarTokens(CancellationToken cancellationToken)
    {
        return Ok(await service.ListarTokensAsync(cancellationToken));
    }

    /// <summary>Cria um token de instalação. O valor é exibido somente nesta resposta.</summary>
    /// <response code="201">Token criado.</response>
    /// <response code="400">Dados inválidos.</response>
    [HttpPost("tokens-registro")]
    [Authorize(Policy = Politicas.Admin)]
    [ProducesResponseType<TokenRegistroCriadoResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<TokenRegistroCriadoResponse>> CriarToken(TokenRegistroRequest request, CancellationToken cancellationToken)
    {
        var criado = await service.CriarTokenAsync(request, Ip(), cancellationToken);
        return Created($"/api/dispositivos/tokens-registro/{criado.Dados.Id}", criado);
    }

    /// <summary>Revoga um token de instalação (dispositivos já registrados continuam funcionando).</summary>
    /// <response code="204">Token revogado.</response>
    /// <response code="404">Token não encontrado.</response>
    [HttpDelete("tokens-registro/{id:int}")]
    [Authorize(Policy = Politicas.Admin)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RevogarToken(int id, CancellationToken cancellationToken)
    {
        await service.RevogarTokenAsync(id, Ip(), cancellationToken);
        return NoContent();
    }

    /// <summary>Trilha de auditoria do Remote Management.</summary>
    /// <response code="200">Página de eventos.</response>
    [HttpGet("auditoria")]
    [Authorize(Policy = Politicas.Admin)]
    [ProducesResponseType<ResultadoPaginado<EventoAuditoriaResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ResultadoPaginado<EventoAuditoriaResponse>>> Auditoria([FromQuery] AuditoriaQuery query, CancellationToken cancellationToken)
    {
        return Ok(await auditoria.ListarAsync(query, cancellationToken));
    }

    private string? Ip() => HttpContext.Connection.RemoteIpAddress?.ToString();
}
