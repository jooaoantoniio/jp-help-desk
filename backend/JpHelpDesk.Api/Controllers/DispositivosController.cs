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
public class DispositivosController(IDispositivoService service, IConsultaAuditoriaService auditoria, IInventarioService inventario) : ControllerBase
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

    /// <summary>Inventário mais recente de hardware e software.</summary>
    /// <response code="200">Inventário.</response>
    /// <response code="204">O agente ainda não enviou inventário.</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    [HttpGet("{id:guid}/inventario")]
    [ProducesResponseType<InventarioResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<InventarioResponse>> Inventario(Guid id, CancellationToken cancellationToken)
    {
        var resposta = await inventario.ObterAsync(id, cancellationToken);
        return resposta is null ? NoContent() : Ok(resposta);
    }

    /// <summary>
    /// Pede ao agente uma coleta de inventário agora. A resposta não espera a coleta: o inventário novo
    /// aparece em alguns segundos em GET /inventario (campo recebidoEm).
    /// </summary>
    /// <response code="202">Pedido enviado ao agente.</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    /// <response code="409">Dispositivo offline.</response>
    /// <response code="400">Dispositivo revogado.</response>
    [HttpPost("{id:guid}/inventario/solicitacoes")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SolicitarInventario(Guid id, CancellationToken cancellationToken)
    {
        await inventario.SolicitarAsync(id, Ip(), cancellationToken);
        return Accepted();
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

    /// <summary>Trilha de auditoria do Remote Management, mais recentes primeiro, com filtros.</summary>
    /// <response code="200">Página de eventos.</response>
    /// <response code="400">Filtro inválido (datas invertidas, ação ou grupo desconhecido...).</response>
    [HttpGet("auditoria")]
    [Authorize(Policy = Politicas.Admin)]
    [ProducesResponseType<ResultadoPaginado<EventoAuditoriaResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ResultadoPaginado<EventoAuditoriaResponse>>> Auditoria([FromQuery] AuditoriaQuery query, CancellationToken cancellationToken)
    {
        return Ok(await auditoria.ListarAsync(query, cancellationToken));
    }

    /// <summary>Valores dos filtros: ações e grupos, pessoas e computadores que aparecem na auditoria.</summary>
    /// <response code="200">Opções.</response>
    [HttpGet("auditoria/opcoes")]
    [Authorize(Policy = Politicas.Admin)]
    [ProducesResponseType<OpcoesAuditoriaResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<OpcoesAuditoriaResponse>> OpcoesAuditoria(CancellationToken cancellationToken)
    {
        return Ok(await auditoria.ObterOpcoesAsync(cancellationToken));
    }

    /// <summary>
    /// Exporta em CSV (UTF-8 com BOM, separador ";") os 10.000 eventos mais recentes do filtro. O cabeçalho
    /// X-Total-Eventos traz quantos o filtro encontrou. A exportação fica registrada na auditoria.
    /// </summary>
    /// <param name="query">Os mesmos filtros da listagem (página e tamanho são ignorados).</param>
    /// <param name="fuso">Fuso dos horários, em nome IANA (ex.: America/Sao_Paulo). Padrão: UTC.</param>
    /// <param name="cancellationToken">Token de cancelamento.</param>
    /// <response code="200">Arquivo CSV.</response>
    /// <response code="400">Filtro inválido.</response>
    [HttpGet("auditoria/exportacao")]
    [Authorize(Policy = Politicas.Admin)]
    [Produces("text/csv")]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK, "text/csv")]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> ExportarAuditoria([FromQuery] AuditoriaQuery query, [FromQuery] string? fuso, CancellationToken cancellationToken)
    {
        var arquivo = await auditoria.ExportarAsync(query, fuso, Ip(), cancellationToken);
        Response.Headers["X-Total-Eventos"] = arquivo.Total.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return File(arquivo.Conteudo, "text/csv; charset=utf-8", arquivo.NomeArquivo);
    }

    private string? Ip() => HttpContext.Connection.RemoteIpAddress?.ToString();
}
