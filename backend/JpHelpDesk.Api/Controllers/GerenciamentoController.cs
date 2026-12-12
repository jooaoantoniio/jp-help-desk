using JpHelpDesk.Api.DTOs.Gerenciamento;
using JpHelpDesk.Api.Infrastructure.Authentication;
using JpHelpDesk.Api.Services.Agentes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace JpHelpDesk.Api.Controllers;

/// <summary>
/// Processos e serviços de um computador (Remote Management, Fase 5 — ADR-020). Ver as listas: equipe. Encerrar
/// processos e iniciar, parar ou reiniciar serviços: permissão "Gerenciamento remoto" (concedida por ADMIN) e a trava
/// liberada na própria máquina. Cada ação vai para a auditoria com técnico, motivo e resultado.
/// </summary>
[ApiController]
[Route("api/dispositivos/{dispositivoId:guid}")]
[Authorize(Policy = Politicas.Equipe)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public class GerenciamentoController(IGerenciamentoRemotoService service) : ControllerBase
{
    /// <summary>Processos em execução agora (com CPU medida em ~1 s).</summary>
    /// <response code="200">Lista lida do computador.</response>
    /// <response code="400">Dispositivo revogado.</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    /// <response code="409">Computador offline ou a lista não pôde ser lida.</response>
    /// <response code="504">O computador não respondeu a tempo.</response>
    [HttpGet("processos")]
    [ProducesResponseType<ListaProcessosResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout)]
    public async Task<ActionResult<ListaProcessosResponse>> ListarProcessos(Guid dispositivoId, CancellationToken cancellationToken) =>
        Ok(await service.ListarProcessosAsync(dispositivoId, cancellationToken));

    /// <summary>Serviços do Windows e o estado de cada um.</summary>
    /// <response code="200">Lista lida do computador.</response>
    /// <response code="400">Dispositivo revogado.</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    /// <response code="409">Computador offline ou a lista não pôde ser lida.</response>
    /// <response code="504">O computador não respondeu a tempo.</response>
    [HttpGet("servicos")]
    [ProducesResponseType<ListaServicosResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout)]
    public async Task<ActionResult<ListaServicosResponse>> ListarServicos(Guid dispositivoId, CancellationToken cancellationToken) =>
        Ok(await service.ListarServicosAsync(dispositivoId, cancellationToken));

    /// <summary>
    /// Encerra um processo. O agente confere se o PID ainda é o mesmo programa (nome e hora de início) e recusa
    /// processos essenciais do Windows e o próprio agente.
    /// </summary>
    /// <response code="200">Resultado (Sucesso false = recusado pelo computador ou pelo Windows, com o motivo).</response>
    /// <response code="400">Dados inválidos, dispositivo revogado ou gerenciamento não liberado na máquina.</response>
    /// <response code="403">Sem a permissão "Gerenciamento remoto".</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    /// <response code="409">Computador offline ou pedidos demais em andamento.</response>
    /// <response code="429">Muitas ações em pouco tempo.</response>
    /// <response code="504">O computador não respondeu a tempo.</response>
    [HttpPost("processos/{pid:int}/encerramento")]
    [EnableRateLimiting(AuthenticationExtensions.PoliticaLimiteComandos)]
    [ProducesResponseType<ResultadoAcaoGerenciamentoResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout)]
    public async Task<ActionResult<ResultadoAcaoGerenciamentoResponse>> EncerrarProcesso(
        Guid dispositivoId, int pid, EncerrarProcessoRequest request, CancellationToken cancellationToken) =>
        Ok(await service.EncerrarProcessoAsync(dispositivoId, pid, request, Ip(), cancellationToken));

    /// <summary>
    /// Inicia, para ou reinicia um serviço. Parar também para os serviços que dependem dele (o Windows exige). O serviço
    /// do próprio agente não pode ser parado nem reiniciado.
    /// </summary>
    /// <response code="200">Resultado (Sucesso false = recusado pelo computador ou pelo Windows, com o motivo).</response>
    /// <response code="400">Dados inválidos, dispositivo revogado ou gerenciamento não liberado na máquina.</response>
    /// <response code="403">Sem a permissão "Gerenciamento remoto".</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    /// <response code="409">Computador offline ou pedidos demais em andamento.</response>
    /// <response code="429">Muitas ações em pouco tempo.</response>
    /// <response code="504">O computador não respondeu a tempo.</response>
    [HttpPost("servicos/{servico}/acoes")]
    [EnableRateLimiting(AuthenticationExtensions.PoliticaLimiteComandos)]
    [ProducesResponseType<ResultadoAcaoGerenciamentoResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout)]
    public async Task<ActionResult<ResultadoAcaoGerenciamentoResponse>> AlterarServico(
        Guid dispositivoId, string servico, AcaoServicoRequest request, CancellationToken cancellationToken) =>
        Ok(await service.AlterarServicoAsync(dispositivoId, servico, request, Ip(), cancellationToken));

    private string? Ip() => HttpContext.Connection.RemoteIpAddress?.ToString();
}
