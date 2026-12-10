using JpHelpDesk.Api.DTOs.Comandos;
using JpHelpDesk.Api.DTOs.Common;
using JpHelpDesk.Api.Infrastructure.Authentication;
using JpHelpDesk.Api.Services.Agentes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace JpHelpDesk.Api.Controllers;

/// <summary>
/// Terminal remoto (Remote Management, Fase 3): comandos avulsos de PowerShell ou CMD em um computador.
/// Exige a permissão "Terminal remoto" (concedida por ADMIN) e o terminal liberado na própria máquina.
/// Tudo fica registrado: técnico, equipamento, comando, motivo, horários, status, código de saída e saída.
/// </summary>
[ApiController]
[Route("api/dispositivos/{dispositivoId:guid}/comandos")]
[Authorize(Policy = Politicas.Equipe)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public class ComandosRemotosController(IComandoRemotoService service) : ControllerBase
{
    /// <summary>
    /// Executa um comando. A resposta não espera o fim: acompanhe por GET /comandos/{id} (status e saída).
    /// </summary>
    /// <response code="202">Comando enviado ao agente.</response>
    /// <response code="400">Dados inválidos, dispositivo revogado ou terminal não liberado na máquina.</response>
    /// <response code="403">Sem a permissão "Terminal remoto".</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    /// <response code="409">Computador offline ou já executando outro comando.</response>
    /// <response code="429">Muitos comandos em pouco tempo.</response>
    [HttpPost]
    [EnableRateLimiting(AuthenticationExtensions.PoliticaLimiteComandos)]
    [ProducesResponseType<ComandoResumoResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ComandoResumoResponse>> Executar(
        Guid dispositivoId, ExecutarComandoRequest request, CancellationToken cancellationToken)
    {
        var comando = await service.ExecutarAsync(dispositivoId, request, Ip(), cancellationToken);
        return AcceptedAtAction(nameof(Obter), new { dispositivoId, comandoId = comando.Id }, comando);
    }

    /// <summary>Histórico de comandos do computador, mais recentes primeiro (sem a saída).</summary>
    /// <response code="200">Página de comandos.</response>
    /// <response code="403">Sem a permissão "Terminal remoto" e não é ADMIN.</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    [HttpGet]
    [ProducesResponseType<ResultadoPaginado<ComandoResumoResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ResultadoPaginado<ComandoResumoResponse>>> Listar(
        Guid dispositivoId, [FromQuery] PaginacaoQuery paginacao, CancellationToken cancellationToken)
    {
        return Ok(await service.ListarAsync(dispositivoId, paginacao, cancellationToken));
    }

    /// <summary>Comando com a saída a partir da sequência <c>aPartirDe</c> (para ler só o que chegou de novo).</summary>
    /// <response code="200">Comando e trechos de saída.</response>
    /// <response code="403">Sem a permissão "Terminal remoto" e não é ADMIN.</response>
    /// <response code="404">Comando não encontrado neste dispositivo.</response>
    [HttpGet("{comandoId:guid}")]
    [ProducesResponseType<ComandoResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ComandoResponse>> Obter(
        Guid dispositivoId, Guid comandoId, [FromQuery] SaidaQuery query, CancellationToken cancellationToken)
    {
        return Ok(await service.ObterAsync(dispositivoId, comandoId, query.APartirDe, cancellationToken));
    }

    /// <summary>Cancela o comando: o agente encerra o processo (e os que ele abriu).</summary>
    /// <response code="202">Cancelamento enviado.</response>
    /// <response code="403">Sem a permissão "Terminal remoto".</response>
    /// <response code="404">Comando não encontrado neste dispositivo.</response>
    /// <response code="409">O comando já terminou.</response>
    [HttpPost("{comandoId:guid}/cancelamento")]
    [ProducesResponseType<ComandoResumoResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ComandoResumoResponse>> Cancelar(Guid dispositivoId, Guid comandoId, CancellationToken cancellationToken)
    {
        return Accepted(await service.CancelarAsync(dispositivoId, comandoId, Ip(), cancellationToken));
    }

    private string? Ip() => HttpContext.Connection.RemoteIpAddress?.ToString();
}
