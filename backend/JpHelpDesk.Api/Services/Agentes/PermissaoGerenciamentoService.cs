using JpHelpDesk.Api.DTOs.Usuarios;
using JpHelpDesk.Api.Exceptions;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Models.Enums;
using JpHelpDesk.Api.Repositories;
using JpHelpDesk.Api.Services.Security;

namespace JpHelpDesk.Api.Services.Agentes;

public interface IPermissaoGerenciamentoService
{
    /// <summary>ADMIN liga/desliga a permissão "Gerenciamento remoto" de um ADMIN ou TECNICO (auditado).</summary>
    Task<UsuarioResponse> AlterarAsync(int usuarioId, bool permitido, string? ip, CancellationToken cancellationToken);

    /// <summary>Usuário atual, se ele pode agir em processos e serviços agora (consulta o banco: vale na hora em que é revogada).</summary>
    /// <exception cref="AcessoNegadoException">Sem a permissão, inativo ou perfil USUARIO.</exception>
    Task<Usuario> GarantirPodeAgirAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Autorização das ações em processos e serviços (Fase 5 — ADR-020). É a segunda chave: a primeira é a trava local
/// no computador, que só o administrador da máquina liga. Mesmo padrão do terminal remoto (ADR-014), mas separada
/// dele: dá para liberar reiniciar um serviço sem liberar comandos.
/// </summary>
public class PermissaoGerenciamentoService(
    IUsuarioRepository usuarios,
    IUsuarioAtual usuarioAtual,
    IAuditoriaService auditoria,
    TimeProvider timeProvider) : IPermissaoGerenciamentoService
{
    public async Task<UsuarioResponse> AlterarAsync(int usuarioId, bool permitido, string? ip, CancellationToken cancellationToken)
    {
        var usuario = await usuarios.ObterPorIdAsync(usuarioId, cancellationToken)
            ?? throw new RecursoNaoEncontradoException($"Usuário {usuarioId} não encontrado.");

        if (permitido && usuario.Perfil == PerfilUsuario.Usuario)
        {
            throw new RegraNegocioException("Somente ADMIN ou TECNICO podem receber a permissão de gerenciamento remoto.");
        }

        if (usuario.GerenciamentoRemoto == permitido)
        {
            return UsuarioResponse.FromEntity(usuario); // idempotente, sem auditoria repetida
        }

        var admin = await usuarioAtual.ObterAsync(cancellationToken);
        usuario.GerenciamentoRemoto = permitido;
        usuario.AtualizadoEm = timeProvider.GetUtcNow();
        await usuarios.SalvarAlteracoesAsync(cancellationToken);

        await auditoria.RegistrarAsync(
            permitido ? AcoesAuditoria.PermissaoGerenciamentoConcedida : AcoesAuditoria.PermissaoGerenciamentoRevogada,
            $"Gerenciamento remoto (processos e serviços) {(permitido ? "permitido" : "retirado")} para {usuario.Nome} ({usuario.Email}) por {admin.Nome}.",
            admin.Id, null, ip, cancellationToken);

        return UsuarioResponse.FromEntity(usuario);
    }

    public async Task<Usuario> GarantirPodeAgirAsync(CancellationToken cancellationToken)
    {
        var logado = await usuarioAtual.ObterAsync(cancellationToken);
        var usuario = await usuarios.ObterPorIdAsync(logado.Id, cancellationToken)
            ?? throw new NaoAutenticadoException("Usuário não encontrado.");

        if (!PodeAgir(usuario))
        {
            throw new AcessoNegadoException("Você não tem a permissão 'Gerenciamento remoto'. Peça a um administrador.");
        }

        return usuario;
    }

    public static bool PodeAgir(Usuario usuario) =>
        usuario is { Ativo: true, GerenciamentoRemoto: true, Perfil: PerfilUsuario.Admin or PerfilUsuario.Tecnico };
}
