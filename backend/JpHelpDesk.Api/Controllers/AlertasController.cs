using JpHelpDesk.Api.DTOs.Alertas;
using JpHelpDesk.Api.Infrastructure.Authentication;
using JpHelpDesk.Api.Models.Enums;
using JpHelpDesk.Api.Services.Agentes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JpHelpDesk.Api.Controllers;

/// <summary>
/// Alertas dos computadores (Fase 5d, ADR-020): offline, CPU, memória, disco e serviço monitorado parado. Cada alerta
/// abre um chamado ligado ao computador e é resolvido sozinho quando a situação normaliza. A equipe vê; só o ADMIN
/// altera as regras.
/// </summary>
[ApiController]
[Authorize(Policy = Politicas.Equipe)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public class AlertasController(IAlertasService alertas) : ControllerBase
{
    /// <summary>Alertas abertos e os 50 resolvidos mais recentes.</summary>
    /// <param name="dispositivoId">Só deste computador (opcional).</param>
    /// <param name="cancellationToken">Token de cancelamento.</param>
    /// <response code="200">Alertas.</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    [HttpGet("api/alertas")]
    [ProducesResponseType<AlertasResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AlertasResponse>> Listar([FromQuery] Guid? dispositivoId, CancellationToken cancellationToken) =>
        Ok(await alertas.ListarAsync(dispositivoId, cancellationToken));

    /// <summary>Regras globais (uma por tipo de alerta).</summary>
    /// <param name="cancellationToken">Token de cancelamento.</param>
    /// <response code="200">Regras.</response>
    [HttpGet("api/alertas/regras")]
    [ProducesResponseType<IReadOnlyList<RegraAlertaResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<RegraAlertaResponse>>> ListarRegras(CancellationToken cancellationToken) =>
        Ok(await alertas.ListarRegrasAsync(cancellationToken));

    /// <summary>Altera uma regra. Vale a partir da próxima avaliação (até 1 minuto).</summary>
    /// <param name="tipo">OFFLINE, CPU, MEMORIA, DISCO ou SERVICO.</param>
    /// <param name="request">Novos valores.</param>
    /// <param name="cancellationToken">Token de cancelamento.</param>
    /// <response code="200">Regra alterada.</response>
    /// <response code="400">Valores fora da faixa.</response>
    [HttpPut("api/alertas/regras/{tipo}")]
    [Authorize(Policy = Politicas.Admin)]
    [ProducesResponseType<RegraAlertaResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<RegraAlertaResponse>> AtualizarRegra(
        TipoAlerta tipo, AtualizarRegraAlertaRequest request, CancellationToken cancellationToken) =>
        Ok(await alertas.AtualizarRegraAsync(tipo, request, Ip(), cancellationToken));

    /// <summary>Serviços monitorados de um computador, com o último estado lido.</summary>
    /// <param name="id">Dispositivo.</param>
    /// <param name="cancellationToken">Token de cancelamento.</param>
    /// <response code="200">Serviços monitorados.</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    [HttpGet("api/dispositivos/{id:guid}/servicos-monitorados")]
    [ProducesResponseType<IReadOnlyList<ServicoMonitoradoResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<ServicoMonitoradoResponse>>> ListarServicos(Guid id, CancellationToken cancellationToken) =>
        Ok(await alertas.ListarServicosMonitoradosAsync(id, cancellationToken));

    /// <summary>
    /// Passa a monitorar um serviço: fora de execução pelo tempo da regra SERVICO, abre um alerta. Só lê o estado
    /// (pela lista da 5a); não exige a permissão nem a trava de gerenciamento, que valem para agir.
    /// </summary>
    /// <param name="id">Dispositivo.</param>
    /// <param name="request">Serviço.</param>
    /// <param name="cancellationToken">Token de cancelamento.</param>
    /// <response code="201">Monitorado.</response>
    /// <response code="400">Nome inválido, limite de 20 por computador ou dispositivo revogado.</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    /// <response code="409">Já monitorado.</response>
    [HttpPost("api/dispositivos/{id:guid}/servicos-monitorados")]
    [ProducesResponseType<ServicoMonitoradoResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ServicoMonitoradoResponse>> MonitorarServico(
        Guid id, MonitorarServicoRequest request, CancellationToken cancellationToken)
    {
        var servico = await alertas.MonitorarServicoAsync(id, request, Ip(), cancellationToken);
        return StatusCode(StatusCodes.Status201Created, servico);
    }

    /// <summary>Deixa de monitorar (um alerta aberto do serviço é resolvido na próxima avaliação).</summary>
    /// <param name="id">Dispositivo.</param>
    /// <param name="servicoId">Serviço monitorado.</param>
    /// <param name="cancellationToken">Token de cancelamento.</param>
    /// <response code="204">Removido.</response>
    /// <response code="404">Dispositivo ou serviço monitorado não encontrado.</response>
    [HttpDelete("api/dispositivos/{id:guid}/servicos-monitorados/{servicoId:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeixarDeMonitorar(Guid id, int servicoId, CancellationToken cancellationToken)
    {
        await alertas.DeixarDeMonitorarAsync(id, servicoId, Ip(), cancellationToken);
        return NoContent();
    }

    private string? Ip() => HttpContext.Connection.RemoteIpAddress?.ToString();
}
