using System.Security.Cryptography;
using System.Text;
using JpHelpDesk.Api.DTOs.Agentes;
using JpHelpDesk.Api.Exceptions;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Repositories;

namespace JpHelpDesk.Api.Services.Agentes;

public interface IAgenteService
{
    Task<RegistroAgenteResponse> RegistrarAsync(RegistroAgenteRequest request, string? ip, CancellationToken cancellationToken);
    Task<DesafioAgenteResponse> CriarDesafioAsync(Guid dispositivoId, CancellationToken cancellationToken);
    Task<AutenticacaoAgenteResponse> AutenticarAsync(AutenticacaoAgenteRequest request, string? ip, CancellationToken cancellationToken);
}

/// <summary>
/// Registro e autenticação dos agentes (endpoints anônimos: o agente ainda não tem token).
/// </summary>
public class AgenteService(
    IDispositivoRepository dispositivos,
    ITokenRegistroRepository tokens,
    IAuditoriaService auditoria,
    DesafiosAgente desafios,
    AgenteTokenService tokenService,
    TimeProvider timeProvider) : IAgenteService
{
    // Mensagens genéricas de propósito: não revelam se o token existe, expirou ou foi revogado.
    private const string TokenRegistroInvalido = "Token de registro inválido, expirado ou esgotado.";
    private const string FalhaAutenticacao = "Não foi possível autenticar o agente.";

    public async Task<RegistroAgenteResponse> RegistrarAsync(RegistroAgenteRequest request, string? ip, CancellationToken cancellationToken)
    {
        var agora = timeProvider.GetUtcNow();

        var chavePublica = LerBase64(request.ChavePublica);
        if (chavePublica is null || !ChavePublicaAgente.EhValida(chavePublica))
        {
            throw new RegraNegocioException("A chave pública deve ser ECDSA P-256 (SubjectPublicKeyInfo em Base64).");
        }

        var token = await tokens.ObterPorHashAsync(HashToken(request.TokenRegistro.Trim()), cancellationToken);
        if (token is null || !token.EstaValido(agora))
        {
            await auditoria.RegistrarAsync(AcoesAuditoria.RegistroRecusado,
                $"Registro recusado para '{request.Hostname}': token inválido.", null, null, ip, cancellationToken);
            throw new NaoAutenticadoException(TokenRegistroInvalido);
        }

        var impressaoDigital = ChavePublicaAgente.ImpressaoDigital(chavePublica);
        if (await dispositivos.ImpressaoDigitalExisteAsync(impressaoDigital, cancellationToken))
        {
            throw new ConflitoException("Esta chave já pertence a um dispositivo registrado.");
        }

        // O uso é consumido no banco de forma atômica: dois registros simultâneos não passam do limite.
        if (!await tokens.ConsumirUsoAsync(token.Id, agora, cancellationToken))
        {
            throw new NaoAutenticadoException(TokenRegistroInvalido);
        }

        var dispositivo = new Dispositivo
        {
            Id = Guid.NewGuid(),
            ChavePublica = chavePublica,
            ImpressaoDigitalChave = impressaoDigital,
            RegistradoEm = agora,
            UltimoIp = ip,
            Ativo = true,
            TokenRegistroId = token.Id
        };
        AplicarIdentificacao(dispositivo, request);

        dispositivos.Adicionar(dispositivo);
        await dispositivos.SalvarAlteracoesAsync(cancellationToken);

        await auditoria.RegistrarAsync(AcoesAuditoria.DispositivoRegistrado,
            $"'{dispositivo.Hostname}' registrado com o token '{token.Descricao}' ({token.Prefixo}…). Chave {impressaoDigital[..16]}…",
            null, dispositivo.Id, ip, cancellationToken);

        return new RegistroAgenteResponse(dispositivo.Id);
    }

    public async Task<DesafioAgenteResponse> CriarDesafioAsync(Guid dispositivoId, CancellationToken cancellationToken)
    {
        // Sempre responde um desafio, mesmo para ID desconhecido: a resposta não revela quais IDs existem.
        // Só desafios de dispositivos existentes ficam guardados (os demais nunca serão aceitos).
        var desafio = await dispositivos.ObterPorIdAsync(dispositivoId, cancellationToken) is not null
            ? desafios.Criar(dispositivoId)
            : Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        return new DesafioAgenteResponse(desafio, timeProvider.GetUtcNow().Add(DesafiosAgente.Validade));
    }

    public async Task<AutenticacaoAgenteResponse> AutenticarAsync(AutenticacaoAgenteRequest request, string? ip, CancellationToken cancellationToken)
    {
        var dispositivoId = request.DispositivoId!.Value;
        var dispositivo = await dispositivos.ObterPorIdAsync(dispositivoId, cancellationToken);

        // O desafio é consumido antes de verificar a assinatura: uma tentativa errada também o invalida.
        if (dispositivo is null || !desafios.Consumir(dispositivoId, request.Desafio))
        {
            throw new NaoAutenticadoException(FalhaAutenticacao);
        }

        var assinatura = LerBase64(request.Assinatura);
        var mensagem = ChavePublicaAgente.MensagemDesafio(dispositivoId, request.Desafio);
        if (assinatura is null || !ChavePublicaAgente.VerificarAssinatura(dispositivo.ChavePublica, mensagem, assinatura))
        {
            await auditoria.RegistrarAsync(AcoesAuditoria.AutenticacaoAgenteRecusada,
                "Assinatura do desafio inválida.", null, dispositivoId, ip, cancellationToken);
            throw new NaoAutenticadoException(FalhaAutenticacao);
        }

        // Só quem tem a chave privada chega aqui, então só ele descobre que foi revogado.
        if (!dispositivo.Ativo)
        {
            throw new AcessoNegadoException("Dispositivo revogado pelo administrador. Reinstale o agente com um novo token.");
        }

        var token = tokenService.GerarToken(dispositivoId);
        return new AutenticacaoAgenteResponse(token.Token, token.ExpiraEm);
    }

    /// <summary>Copia os dados do computador informados pelo agente.</summary>
    public static void AplicarIdentificacao(Dispositivo dispositivo, IdentificacaoAgente dados)
    {
        dispositivo.Hostname = dados.Hostname.Trim();
        dispositivo.Dominio = string.IsNullOrWhiteSpace(dados.Dominio) ? null : dados.Dominio.Trim();
        dispositivo.SistemaOperacional = dados.SistemaOperacional.Trim();
        dispositivo.VersaoSistema = dados.VersaoSistema.Trim();
        dispositivo.TipoInstalacao = dados.TipoInstalacao.Trim();
        dispositivo.Arquitetura = dados.Arquitetura.Trim();
        dispositivo.VersaoAgente = dados.VersaoAgente.Trim();
        dispositivo.TerminalRemotoHabilitado = dados.TerminalRemoto;
        dispositivo.AcessoNaoAssistidoHabilitado = dados.AcessoNaoAssistido;
        dispositivo.GerenciamentoRemotoHabilitado = dados.GerenciamentoRemoto;
        dispositivo.TransferenciaArquivosHabilitado = dados.TransferenciaArquivos;
    }

    /// <summary>SHA-256 (hex) do token de registro: é o que fica gravado no banco.</summary>
    public static string HashToken(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static byte[]? LerBase64(string texto)
    {
        try
        {
            return Convert.FromBase64String(texto);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
