using System.Security.Cryptography;
using JpHelpDesk.Api.DTOs.Common;
using JpHelpDesk.Api.DTOs.Dispositivos;
using JpHelpDesk.Api.Exceptions;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Repositories;
using JpHelpDesk.Api.Services.Security;

namespace JpHelpDesk.Api.Services.Agentes;

public interface IDispositivoService
{
    Task<ResultadoPaginado<DispositivoResponse>> ListarAsync(DispositivoQuery query, CancellationToken cancellationToken);
    Task<ResumoDispositivosResponse> ObterResumoAsync(CancellationToken cancellationToken);
    Task<DispositivoResponse> ObterPorIdAsync(Guid id, CancellationToken cancellationToken);
    Task RevogarAsync(Guid id, string? ip, CancellationToken cancellationToken);
    Task<ResultadoPaginado<LogAgenteResponse>> ListarLogsAsync(Guid id, PaginacaoQuery paginacao, CancellationToken cancellationToken);

    Task<IReadOnlyList<TokenRegistroResponse>> ListarTokensAsync(CancellationToken cancellationToken);
    Task<TokenRegistroCriadoResponse> CriarTokenAsync(TokenRegistroRequest request, string? ip, CancellationToken cancellationToken);
    Task RevogarTokenAsync(int id, string? ip, CancellationToken cancellationToken);
}

/// <summary>
/// Gestão dos dispositivos e dos tokens de instalação pelo HelpDesk Web.
/// </summary>
public class DispositivoService(
    IDispositivoRepository dispositivos,
    ITokenRegistroRepository tokens,
    IAuditoriaService auditoria,
    ConexoesAgentes conexoes,
    IUsuarioAtual usuarioAtual,
    TimeProvider timeProvider) : IDispositivoService
{
    /// <summary>Prefixo dos tokens de instalação: facilita reconhecê-los (ex.: em varreduras de segredos vazados).</summary>
    public const string PrefixoToken = "jpa_";

    public async Task<ResultadoPaginado<DispositivoResponse>> ListarAsync(DispositivoQuery query, CancellationToken cancellationToken)
    {
        var online = conexoes.Online();
        var pagina = await dispositivos.ListarAsync(query, online, cancellationToken);
        return pagina.Map(d => DispositivoResponse.FromEntity(d, online.Contains(d.Id), conexoes.SessoesDe(d.Id)));
    }

    public async Task<ResumoDispositivosResponse> ObterResumoAsync(CancellationToken cancellationToken)
    {
        var total = await dispositivos.ContarAtivosAsync(cancellationToken);
        var online = await dispositivos.ListarAsync(
            new DispositivoQuery { Online = true, Ativo = true, TamanhoPagina = 1 }, conexoes.Online(), cancellationToken);
        return new ResumoDispositivosResponse(total, online.TotalItens, total - online.TotalItens);
    }

    public async Task<DispositivoResponse> ObterPorIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var dispositivo = await ObterEntidadeAsync(id, cancellationToken);
        return DispositivoResponse.FromEntity(dispositivo, conexoes.EstaOnline(id), conexoes.SessoesDe(id));
    }

    public async Task RevogarAsync(Guid id, string? ip, CancellationToken cancellationToken)
    {
        var dispositivo = await ObterEntidadeAsync(id, cancellationToken);
        if (!dispositivo.Ativo)
        {
            return; // idempotente
        }

        var usuario = await usuarioAtual.ObterAsync(cancellationToken);

        dispositivo.Ativo = false;
        dispositivo.RevogadoEm = timeProvider.GetUtcNow();
        await dispositivos.SalvarAlteracoesAsync(cancellationToken);

        // A revogação vale na hora: derruba a conexão WSS aberta e o agente não consegue novo token.
        var derrubadas = conexoes.Derrubar(id);

        await auditoria.RegistrarAsync(AcoesAuditoria.DispositivoRevogado,
            $"'{dispositivo.Hostname}' revogado por {usuario.Nome}. Conexões encerradas: {derrubadas}.",
            usuario.Id, id, ip, cancellationToken);
    }

    public async Task<ResultadoPaginado<LogAgenteResponse>> ListarLogsAsync(Guid id, PaginacaoQuery paginacao, CancellationToken cancellationToken)
    {
        await ObterEntidadeAsync(id, cancellationToken); // 404 se não existir
        return (await dispositivos.ListarLogsAsync(id, paginacao, cancellationToken)).Map(LogAgenteResponse.FromEntity);
    }

    public async Task<IReadOnlyList<TokenRegistroResponse>> ListarTokensAsync(CancellationToken cancellationToken)
    {
        var agora = timeProvider.GetUtcNow();
        return [.. (await tokens.ListarAsync(cancellationToken)).Select(t => TokenRegistroResponse.FromEntity(t, agora))];
    }

    public async Task<TokenRegistroCriadoResponse> CriarTokenAsync(TokenRegistroRequest request, string? ip, CancellationToken cancellationToken)
    {
        var usuario = await usuarioAtual.ObterAsync(cancellationToken);
        var agora = timeProvider.GetUtcNow();

        // 256 bits aleatórios em Base64Url (sem caracteres que atrapalhem na linha de comando do instalador).
        var valor = PrefixoToken + Base64Url(RandomNumberGenerator.GetBytes(32));

        var token = new TokenRegistroAgente
        {
            Descricao = request.Descricao.Trim(),
            HashToken = AgenteService.HashToken(valor),
            Prefixo = valor[..10],
            UsosMaximos = request.UsosMaximos,
            CriadoEm = agora,
            ExpiraEm = agora.AddHours(request.ValidadeHoras),
            CriadoPorId = usuario.Id
        };

        tokens.Adicionar(token);
        await tokens.SalvarAlteracoesAsync(cancellationToken);

        await auditoria.RegistrarAsync(AcoesAuditoria.TokenRegistroCriado,
            $"Token '{token.Descricao}' ({token.Prefixo}…) criado por {usuario.Nome}: {token.UsosMaximos} uso(s), válido até {token.ExpiraEm:u}.",
            usuario.Id, null, ip, cancellationToken);

        token.CriadoPor = new Usuario { Id = usuario.Id, Nome = usuario.Nome };
        return new TokenRegistroCriadoResponse(valor, TokenRegistroResponse.FromEntity(token, agora));
    }

    public async Task RevogarTokenAsync(int id, string? ip, CancellationToken cancellationToken)
    {
        var token = await tokens.ObterPorIdAsync(id, cancellationToken)
            ?? throw new RecursoNaoEncontradoException($"Token de registro {id} não encontrado.");

        if (token.RevogadoEm is not null)
        {
            return;
        }

        var usuario = await usuarioAtual.ObterAsync(cancellationToken);
        token.RevogadoEm = timeProvider.GetUtcNow();
        await tokens.SalvarAlteracoesAsync(cancellationToken);

        await auditoria.RegistrarAsync(AcoesAuditoria.TokenRegistroRevogado,
            $"Token '{token.Descricao}' ({token.Prefixo}…) revogado por {usuario.Nome}.", usuario.Id, null, ip, cancellationToken);
    }

    private async Task<Dispositivo> ObterEntidadeAsync(Guid id, CancellationToken cancellationToken) =>
        await dispositivos.ObterPorIdAsync(id, cancellationToken)
            ?? throw new RecursoNaoEncontradoException($"Dispositivo {id} não encontrado.");

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
