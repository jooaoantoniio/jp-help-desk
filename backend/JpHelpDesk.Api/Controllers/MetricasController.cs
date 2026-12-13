using JpHelpDesk.Api.DTOs.Metricas;
using JpHelpDesk.Api.Infrastructure.Authentication;
using JpHelpDesk.Api.Services.Agentes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JpHelpDesk.Api.Controllers;

/// <summary>
/// Monitoramento contínuo (Fase 5c, ADR-020): CPU, memória e disco a cada minuto, guardados por 30 dias. Leitura
/// para a equipe (ADMIN/TECNICO), como o inventário.
/// </summary>
[ApiController]
[Route("api/dispositivos/{id:guid}/metricas")]
[Authorize(Policy = Politicas.Equipe)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public class MetricasController(IMetricasService metricas) : ControllerBase
{
    /// <summary>Histórico resumido em pontos e a amostra mais recente.</summary>
    /// <param name="id">Dispositivo.</param>
    /// <param name="periodo">"1h" (pontos de 1 min), "24h" (15 min), "7d" (1 h) ou "30d" (6 h). Padrão: "24h".</param>
    /// <param name="cancellationToken">Token de cancelamento.</param>
    /// <response code="200">Histórico (sem pontos se o agente ainda não mandou amostras).</response>
    /// <response code="400">Período inválido.</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    [HttpGet]
    [ProducesResponseType<MetricasResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MetricasResponse>> Obter(Guid id, [FromQuery] string? periodo, CancellationToken cancellationToken)
    {
        return Ok(await metricas.ObterAsync(id, periodo, cancellationToken));
    }
}
