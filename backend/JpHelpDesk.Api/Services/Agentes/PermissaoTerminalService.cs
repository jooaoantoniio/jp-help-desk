using JpHelpDesk.Api.DTOs.Usuarios;
using JpHelpDesk.Api.Exceptions;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Models.Enums;
using JpHelpDesk.Api.Repositories;
using JpHelpDesk.Api.Services.Security;

namespace JpHelpDesk.Api.Services.Agentes;

public interface IPermissaoTerminalService
{
    /// <summary>ADMIN liga/desliga a permissão "Terminal remoto" de um ADMIN ou TECNICO (auditado).</summary>
    Task<UsuarioResponse> AlterarAsync(int usuarioId, bool permitido, string? ip, CancellationToken cancellationToken);

    /// <summary>Usuário atual, se ele pode executar comandos agora (consulta o banco: vale na hora em que é revogada).</summary>
    /// <exception cref="AcessoNegadoException">Sem a permissão, inativo ou perfil USUARIO.</exception>
    Task<Usuario> GarantirPodeExecutarAsync(CancellationToken cancellationToken);

    /// <summary>Histórico e saída dos comandos: quem tem a permissão ou ADMIN (auditoria).</summary>
    /// <exception cref="AcessoNegadoException">Sem acesso.</exception>
    Task<Usuario> GarantirPodeConsultarAsync(CancellationToken cancellationToken);
}

/// <summary>Autorização específica do terminal remoto (Fase 3 — ADR-014).</summary>
public class PermissaoTerminalService(
    IUsuarioRepository usuarios,
    IUsuarioAtual usuarioAtual,
    IAuditoriaService auditoria,
    TimeProvider timeProvider) : IPermissaoTerminalService
{
    public async Task<UsuarioResponse> AlterarAsync(int usuarioId, bool permitido, string? ip, CancellationToken cancellationToken)
    {
        var usuario = await usuarios.ObterPorIdAsync(usuarioId, cancellationToken)
            ?? throw new RecursoNaoEncontradoException($"Usuário {usuarioId} não encontrado.");

        if (permitido && usuario.Perfil == PerfilUsuario.Usuario)
        {
            throw new RegraNegocioException("Somente ADMIN ou TECNICO podem receber a permissão de terminal remoto.");
        }

        if (usuario.TerminalRemoto == permitido)
        {
            return UsuarioResponse.FromEntity(usuario); // idempotente, sem auditoria repetida
        }

        var admin = await usuarioAtual.ObterAsync(cancellationToken);
        usuario.TerminalRemoto = permitido;
        usuario.AtualizadoEm = timeProvider.GetUtcNow();
        await usuarios.SalvarAlteracoesAsync(cancellationToken);

        await auditoria.RegistrarAsync(
            permitido ? AcoesAuditoria.PermissaoTerminalConcedida : AcoesAuditoria.PermissaoTerminalRevogada,
            $"Terminal remoto {(permitido ? "permitido" : "retirado")} para {usuario.Nome} ({usuario.Email}) por {admin.Nome}.",
            admin.Id, null, ip, cancellationToken);

        return UsuarioResponse.FromEntity(usuario);
    }

    public async Task<Usuario> GarantirPodeExecutarAsync(CancellationToken cancellationToken)
    {
        var usuario = await ObterAtualAsync(cancellationToken);
        if (!PodeExecutar(usuario))
        {
            throw new AcessoNegadoException("Você não tem a permissão 'Terminal remoto'. Peça a um administrador.");
        }

        return usuario;
    }

    public async Task<Usuario> GarantirPodeConsultarAsync(CancellationToken cancellationToken)
    {
        var usuario = await ObterAtualAsync(cancellationToken);
        if (!PodeExecutar(usuario) && usuario is not { Ativo: true, Perfil: PerfilUsuario.Admin })
        {
            throw new AcessoNegadoException("O histórico do terminal remoto é visível só para quem tem a permissão ou para ADMIN.");
        }

        return usuario;
    }

    public static bool PodeExecutar(Usuario usuario) =>
        usuario is { Ativo: true, TerminalRemoto: true, Perfil: PerfilUsuario.Admin or PerfilUsuario.Tecnico };

    private async Task<Usuario> ObterAtualAsync(CancellationToken cancellationToken)
    {
        var logado = await usuarioAtual.ObterAsync(cancellationToken);
        return await usuarios.ObterPorIdAsync(logado.Id, cancellationToken)
            ?? throw new NaoAutenticadoException("Usuário não encontrado.");
    }
}
