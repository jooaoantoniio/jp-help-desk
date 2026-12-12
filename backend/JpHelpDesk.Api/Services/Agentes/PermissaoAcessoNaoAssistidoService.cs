using JpHelpDesk.Api.DTOs.Usuarios;
using JpHelpDesk.Api.Exceptions;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Models.Enums;
using JpHelpDesk.Api.Repositories;
using JpHelpDesk.Api.Services.Security;

namespace JpHelpDesk.Api.Services.Agentes;

public interface IPermissaoAcessoNaoAssistidoService
{
    /// <summary>
    /// ADMIN liga/desliga a permissão "Acesso não assistido" de um ADMIN ou TECNICO (auditado). Retirar a permissão
    /// encerra na hora as sessões não assistidas que a pessoa tiver em andamento.
    /// </summary>
    Task<UsuarioResponse> AlterarAsync(int usuarioId, bool permitido, string? ip, CancellationToken cancellationToken);
}

/// <summary>
/// Autorização do acesso remoto sem aceite (Fase 4, parte 4 — ADR-018). É a segunda chave: a primeira é a trava
/// local no computador, que só o administrador da máquina liga. Mesmo padrão do terminal remoto (ADR-014).
/// </summary>
public class PermissaoAcessoNaoAssistidoService(
    IUsuarioRepository usuarios,
    IUsuarioAtual usuarioAtual,
    IAuditoriaService auditoria,
    ISessaoRemotaService sessoes,
    TimeProvider timeProvider) : IPermissaoAcessoNaoAssistidoService
{
    public async Task<UsuarioResponse> AlterarAsync(int usuarioId, bool permitido, string? ip, CancellationToken cancellationToken)
    {
        var usuario = await usuarios.ObterPorIdAsync(usuarioId, cancellationToken)
            ?? throw new RecursoNaoEncontradoException($"Usuário {usuarioId} não encontrado.");

        if (permitido && usuario.Perfil == PerfilUsuario.Usuario)
        {
            throw new RegraNegocioException("Somente ADMIN ou TECNICO podem receber a permissão de acesso não assistido.");
        }

        if (usuario.AcessoNaoAssistido == permitido)
        {
            return UsuarioResponse.FromEntity(usuario); // idempotente, sem auditoria repetida
        }

        var admin = await usuarioAtual.ObterAsync(cancellationToken);
        usuario.AcessoNaoAssistido = permitido;
        usuario.AtualizadoEm = timeProvider.GetUtcNow();
        await usuarios.SalvarAlteracoesAsync(cancellationToken);

        await auditoria.RegistrarAsync(
            permitido ? AcoesAuditoria.PermissaoAcessoNaoAssistidoConcedida : AcoesAuditoria.PermissaoAcessoNaoAssistidoRevogada,
            $"Acesso não assistido {(permitido ? "permitido" : "retirado")} para {usuario.Nome} ({usuario.Email}) por {admin.Nome}.",
            admin.Id, null, ip, cancellationToken);

        if (!permitido)
        {
            await sessoes.EncerrarNaoAssistidasDoUsuarioAsync(usuario.Id,
                $"Encerrada: {admin.Nome} retirou a permissão de acesso não assistido de {usuario.Nome}.", ip, cancellationToken);
        }

        return UsuarioResponse.FromEntity(usuario);
    }

    public static bool PodeUsar(Usuario usuario) =>
        usuario is { Ativo: true, AcessoNaoAssistido: true, Perfil: PerfilUsuario.Admin or PerfilUsuario.Tecnico };
}
