using JpHelpDesk.Api.DTOs.Common;
using JpHelpDesk.Api.DTOs.Dispositivos;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Repositories;

namespace JpHelpDesk.Api.Services.Agentes;

public interface IAuditoriaService
{
    Task RegistrarAsync(string acao, string detalhes, int? usuarioId, Guid? dispositivoId, string? ip, CancellationToken cancellationToken);
    Task<ResultadoPaginado<EventoAuditoriaResponse>> ListarAsync(AuditoriaQuery query, CancellationToken cancellationToken);
}

/// <summary>Trilha de auditoria do Remote Management.</summary>
public class AuditoriaService(IAuditoriaRepository repository, TimeProvider timeProvider) : IAuditoriaService
{
    private const int TamanhoMaximoDetalhes = 1000;

    public Task RegistrarAsync(string acao, string detalhes, int? usuarioId, Guid? dispositivoId, string? ip, CancellationToken cancellationToken) =>
        repository.RegistrarAsync(new EventoAuditoria
        {
            Acao = acao,
            Detalhes = detalhes.Length > TamanhoMaximoDetalhes ? detalhes[..TamanhoMaximoDetalhes] : detalhes,
            UsuarioId = usuarioId,
            DispositivoId = dispositivoId,
            Ip = ip,
            OcorridoEm = timeProvider.GetUtcNow()
        }, cancellationToken);

    public async Task<ResultadoPaginado<EventoAuditoriaResponse>> ListarAsync(AuditoriaQuery query, CancellationToken cancellationToken) =>
        (await repository.ListarAsync(query, cancellationToken)).Map(EventoAuditoriaResponse.FromEntity);
}
