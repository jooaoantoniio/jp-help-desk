using JpHelpDesk.Api.DTOs.Arquivos;
using JpHelpDesk.Api.Infrastructure.Authentication;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Services.Agentes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Net.Http.Headers;

namespace JpHelpDesk.Api.Controllers;

/// <summary>
/// Arquivos de um computador (Remote Management, Fase 5, parte 5b — ADR-020). Tudo exige a permissão "Transferência
/// de arquivos" (concedida por ADMIN) e a trava liberada na própria máquina. Até 100 MB por arquivo; o servidor só
/// repassa os bytes (nada fica guardado) e registra caminho, tamanho e SHA-256 na auditoria.
/// </summary>
[ApiController]
[Route("api/dispositivos/{dispositivoId:guid}/arquivos")]
[Authorize(Policy = Politicas.Equipe)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public class ArquivosController(IArquivosRemotosService service, ILogger<ArquivosController> logger) : ControllerBase
{
    /// <summary>Conteúdo de uma pasta do computador (sem caminho: as unidades).</summary>
    /// <param name="dispositivoId">ID do dispositivo.</param>
    /// <param name="caminho">Pasta, ex.: C:\Users. Vazio = unidades.</param>
    /// <param name="cancellationToken">Token de cancelamento da requisição.</param>
    /// <response code="200">Pastas primeiro, depois arquivos (até 2000 itens).</response>
    /// <response code="400">Caminho longo demais, dispositivo revogado ou transferência não liberada na máquina.</response>
    /// <response code="403">Sem a permissão "Transferência de arquivos".</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    /// <response code="409">Computador offline ou pasta recusada (não existe, protegida, acesso negado).</response>
    /// <response code="504">O computador não respondeu a tempo.</response>
    [HttpGet]
    [ProducesResponseType<PastaResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout)]
    public async Task<ActionResult<PastaResponse>> ListarPasta(Guid dispositivoId, [FromQuery] string? caminho, CancellationToken cancellationToken) =>
        Ok(await service.ListarPastaAsync(dispositivoId, caminho, cancellationToken));

    /// <summary>
    /// Baixa um arquivo do computador (até 100 MB). A resposta é o próprio arquivo; se a cópia falhar no meio
    /// (computador desconectou, arquivo mudou, SHA-256 diferente), a conexão é interrompida e o navegador não recebe um
    /// arquivo pela metade como se estivesse completo.
    /// </summary>
    /// <param name="dispositivoId">ID do dispositivo.</param>
    /// <param name="request">Caminho do arquivo e motivo.</param>
    /// <response code="200">O arquivo (application/octet-stream).</response>
    /// <response code="400">Dados inválidos, dispositivo revogado ou transferência não liberada na máquina.</response>
    /// <response code="403">Sem a permissão "Transferência de arquivos".</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    /// <response code="409">Computador offline ou arquivo recusado (não existe, protegido, maior que 100 MB...).</response>
    /// <response code="429">Muitas transferências em pouco tempo.</response>
    /// <response code="504">O computador não respondeu a tempo.</response>
    [HttpPost("download")]
    [EnableRateLimiting(AuthenticationExtensions.PoliticaLimiteComandos)]
    [ProducesResponseType<FileStreamResult>(StatusCodes.Status200OK, "application/octet-stream")]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout)]
    public async Task Baixar(Guid dispositivoId, BaixarArquivoRequest request)
    {
        var download = await service.AbrirDownloadAsync(dispositivoId, request, Ip(), HttpContext.RequestAborted);

        Response.ContentType = "application/octet-stream";
        Response.ContentLength = download.TamanhoBytes;
        Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
        {
            FileNameStar = download.Nome // RFC 5987: acentos chegam certos ao navegador
        }.ToString();
        Response.Headers.CacheControl = "no-store";

        try
        {
            await download.CopiarParaAsync(Response.Body, HttpContext.RequestAborted);
        }
        catch (Exception e)
        {
            // Os cabeçalhos (200, tamanho) já foram enviados: não dá para virar um ProblemDetails. Interromper a conexão
            // faz o navegador ver um erro, em vez de um arquivo incompleto. A auditoria já registrou a falha.
            logger.LogWarning("Download de {DispositivoId} interrompido: {Erro}", dispositivoId, e.Message);
            HttpContext.Abort();
        }
    }

    /// <summary>
    /// Envia um arquivo para uma pasta do computador (até 100 MB). O corpo é o arquivo (application/octet-stream), com
    /// Content-Length. O agente grava num arquivo parcial e só dá o nome final se o tamanho e o SHA-256 conferirem;
    /// nunca sobrescreve um arquivo existente.
    /// </summary>
    /// <param name="dispositivoId">ID do dispositivo.</param>
    /// <param name="pasta">Pasta de destino, ex.: C:\Users\maria\Desktop.</param>
    /// <param name="nome">Nome do arquivo a criar.</param>
    /// <param name="motivo">Motivo (5 a 500 caracteres).</param>
    /// <param name="cancellationToken">Token de cancelamento da requisição.</param>
    /// <response code="200">Arquivo gravado (caminho, tamanho e SHA-256).</response>
    /// <response code="400">Dados inválidos, dispositivo revogado ou transferência não liberada na máquina.</response>
    /// <response code="403">Sem a permissão "Transferência de arquivos".</response>
    /// <response code="404">Dispositivo não encontrado.</response>
    /// <response code="409">Computador offline ou gravação recusada (arquivo já existe, pasta protegida, sem espaço...).</response>
    /// <response code="413">Maior que 100 MB.</response>
    /// <response code="429">Muitas transferências em pouco tempo.</response>
    /// <response code="504">O computador não respondeu a tempo.</response>
    [HttpPost("envio")]
    [Consumes("application/octet-stream")]
    [RequestSizeLimit(LimitesArquivos.MaximoBytes)]
    [EnableRateLimiting(AuthenticationExtensions.PoliticaLimiteComandos)]
    [ProducesResponseType<ArquivoEnviadoResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout)]
    public async Task<ActionResult<ArquivoEnviadoResponse>> Enviar(
        Guid dispositivoId, [FromQuery] string pasta, [FromQuery] string nome, [FromQuery] string motivo, CancellationToken cancellationToken) =>
        Ok(await service.EnviarAsync(dispositivoId, pasta, nome, motivo, Request.ContentLength, Request.Body, Ip(), cancellationToken));

    private string? Ip() => HttpContext.Connection.RemoteIpAddress?.ToString();
}
