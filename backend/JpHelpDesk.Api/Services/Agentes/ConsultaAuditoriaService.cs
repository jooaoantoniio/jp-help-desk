using System.Globalization;
using JpHelpDesk.Api.DTOs.Common;
using JpHelpDesk.Api.DTOs.Dispositivos;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Repositories;
using JpHelpDesk.Api.Services.Security;

namespace JpHelpDesk.Api.Services.Agentes;

/// <summary>Arquivo CSV pronto para download.</summary>
public record ExportacaoAuditoria(byte[] Conteudo, string NomeArquivo, int Total, int Exportados);

/// <summary>Consulta e exportação da trilha de auditoria (tela "Auditoria", Fase 5e). Somente ADMIN.</summary>
public interface IConsultaAuditoriaService
{
    Task<ResultadoPaginado<EventoAuditoriaResponse>> ListarAsync(AuditoriaQuery query, CancellationToken cancellationToken);

    Task<OpcoesAuditoriaResponse> ObterOpcoesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Os <see cref="ConsultaAuditoriaService.MaximoExportacao"/> eventos mais recentes do filtro, em CSV, com o horário no fuso pedido
    /// (nome IANA, ex.: America/Sao_Paulo; UTC quando ausente ou desconhecido). A própria exportação vai para a auditoria.
    /// </summary>
    Task<ExportacaoAuditoria> ExportarAsync(AuditoriaQuery query, string? fuso, string? ip, CancellationToken cancellationToken);
}

public class ConsultaAuditoriaService(
    IAuditoriaRepository repository,
    IAuditoriaService auditoria,
    IUsuarioAtual usuarioAtual,
    TimeProvider timeProvider) : IConsultaAuditoriaService
{
    /// <summary>Limite de linhas por arquivo: acima disso, a pessoa refina o período.</summary>
    public const int MaximoExportacao = 10_000;

    public async Task<ResultadoPaginado<EventoAuditoriaResponse>> ListarAsync(AuditoriaQuery query, CancellationToken cancellationToken) =>
        (await repository.ListarAsync(query, cancellationToken)).Map(EventoAuditoriaResponse.FromLinha);

    public async Task<OpcoesAuditoriaResponse> ObterOpcoesAsync(CancellationToken cancellationToken) =>
        new(CatalogoAuditoria.Acoes, CatalogoAuditoria.Grupos,
            await repository.ListarUsuariosAuditadosAsync(cancellationToken),
            await repository.ListarDispositivosAuditadosAsync(cancellationToken));

    public async Task<ExportacaoAuditoria> ExportarAsync(AuditoriaQuery query, string? fuso, string? ip, CancellationToken cancellationToken)
    {
        var usuario = await usuarioAtual.ObterAsync(cancellationToken);
        var zona = Fuso(fuso);
        var (total, linhas) = await repository.ListarParaExportarAsync(query, MaximoExportacao, cancellationToken);

        await auditoria.RegistrarAsync(AcoesAuditoria.AuditoriaExportada,
            $"{usuario.Nome} exportou {linhas.Count} de {total} eventos da auditoria em CSV. Filtros: {DescreverFiltros(query)}.",
            usuario.Id, null, ip, cancellationToken);

        var agora = TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), zona);
        var nome = $"auditoria-{agora.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}.csv";
        return new ExportacaoAuditoria(CsvAuditoria.Gerar(linhas, zona), nome, total, linhas.Count);
    }

    /// <summary>Fuso pelo nome IANA que o navegador informa; UTC quando ele não existe neste servidor.</summary>
    public static TimeZoneInfo Fuso(string? nome) =>
        !string.IsNullOrWhiteSpace(nome) && nome.Length <= 64 && TimeZoneInfo.TryFindSystemTimeZoneById(nome, out var zona)
            ? zona
            : TimeZoneInfo.Utc;

    public static string DescreverFiltros(AuditoriaQuery q)
    {
        var partes = new List<string>();
        if (q.De.HasValue) partes.Add($"de {q.De.Value:O}");
        if (q.Ate.HasValue) partes.Add($"até {q.Ate.Value:O}");
        if (q.DispositivoId.HasValue) partes.Add($"computador {q.DispositivoId}");
        if (q.UsuarioId.HasValue) partes.Add($"usuário #{q.UsuarioId}");
        if (q.SemUsuario) partes.Add("sem usuário");
        if (!string.IsNullOrEmpty(q.Grupo)) partes.Add($"grupo \"{q.Grupo}\"");
        if (!string.IsNullOrEmpty(q.Acao)) partes.Add($"ação {q.Acao}");
        if (!string.IsNullOrWhiteSpace(q.Texto)) partes.Add($"texto \"{q.Texto.Trim()}\"");
        return partes.Count == 0 ? "nenhum" : string.Join(", ", partes);
    }
}
