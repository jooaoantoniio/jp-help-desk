using System.Security.Claims;
using System.Threading.RateLimiting;
using JpHelpDesk.Api.Models.Enums;
using JpHelpDesk.Api.Repositories;
using JpHelpDesk.Api.Services.Agentes;
using JpHelpDesk.Api.Services.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace JpHelpDesk.Api.Infrastructure.Authentication;

public static class AuthenticationExtensions
{
    public const string PoliticaLimiteLogin = "login";
    public const string PoliticaLimiteAgente = "agente";

    /// <summary>Execução de comandos do terminal remoto, por usuário.</summary>
    public const string PoliticaLimiteComandos = "comandos";

    /// <summary>Esquema de autenticação dos Windows Agents (JWT com audiência "JpHelpDesk.Agente").</summary>
    public const string EsquemaAgente = "Agente";

    /// <summary>
    /// Configura autenticação JWT Bearer, autorização (protegido por padrão) e limite de tentativas de login.
    /// </summary>
    public static IServiceCollection AddJwtAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        // Valida a configuração na inicialização: sem chave válida, a API nem sobe.
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.Secao))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddScoped<ITokenService, JwtTokenService>();
        services.AddHttpContextAccessor();
        services.AddScoped<IUsuarioAtual, UsuarioAtualPorToken>();

        // Dois esquemas: o padrão (usuários do HelpDesk) e o dos Windows Agents, com audiência e chave próprias.
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer()
            .AddJwtBearer(EsquemaAgente);
        ConfigurarEsquemaAgente(services);

        // Configurado a partir de IOptions<JwtOptions> (resolvido só quando a aplicação já está montada),
        // o que permite aos testes substituir a configuração.
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((options, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;

                // Mantém os nomes originais das claims ("sub", "role"...), sem o mapeamento legado da Microsoft.
                options.MapInboundClaims = false;

                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Emissor,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audiencia,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = JwtTokenService.CriarChave(jwt.ChaveSecreta),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = JwtTokenService.Claims.Nome,
                    RoleClaimType = JwtTokenService.Claims.Perfil
                };

                options.Events = new JwtBearerEvents
                {
                    // O WebSocket do navegador não envia o cabeçalho Authorization: o cliente SignalR manda o token
                    // em ?access_token=. Aceito SÓ no hub de acesso remoto (em qualquer outra rota, token na URL é
                    // ignorado — URLs acabam em logs).
                    OnMessageReceived = context =>
                    {
                        if (context.Request.Path.StartsWithSegments(Hubs.AcessoRemotoHub.Rota)
                            && context.Request.Query["access_token"] is { Count: 1 } token)
                        {
                            context.Token = token;
                        }

                        return Task.CompletedTask;
                    },

                    // Token válido não basta: o usuário precisa continuar ativo e com o mesmo perfil.
                    // Assim, desativar alguém ou mudar seu perfil revoga os tokens já emitidos.
                    OnTokenValidated = async context =>
                    {
                        var principal = context.Principal!;
                        var repositorio = context.HttpContext.RequestServices.GetRequiredService<IUsuarioRepository>();

                        if (!int.TryParse(principal.FindFirstValue(JwtTokenService.Claims.Id), out var id))
                        {
                            context.Fail("Token sem identificação do usuário.");
                            return;
                        }

                        var perfilAtual = await repositorio.ObterPerfilSeAtivoAsync(id, context.HttpContext.RequestAborted);

                        if (perfilAtual is null || perfilAtual.Value.ToApiString() != principal.FindFirstValue(JwtTokenService.Claims.Perfil))
                        {
                            context.Fail("Usuário inativo ou com perfil alterado. Faça login novamente.");
                        }
                    }
                };
            });

        // Protegido por padrão: todo endpoint exige usuário autenticado, exceto os marcados com [AllowAnonymous].
        // Políticas por perfil para os endpoints restritos.
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(Politicas.Admin, policy => policy.RequireRole(PerfilUsuario.Admin.ToApiString()))
            .AddPolicy(Politicas.Equipe, policy => policy.RequireRole(
                PerfilUsuario.Admin.ToApiString(),
                PerfilUsuario.Tecnico.ToApiString()))
            // Hub dos agentes: só o esquema do agente é avaliado, então um token de usuário nunca serve.
            .AddPolicy(Politicas.Agente, policy => policy
                .AddAuthenticationSchemes(EsquemaAgente)
                .RequireAuthenticatedUser()
                .RequireClaim(AgenteTokenService.Claims.Tipo, AgenteTokenService.Claims.TipoAgente));

        // Limita tentativas de login por IP (proteção contra força bruta). Configurável para os testes
        // automatizados, em que todas as requisições vêm do mesmo "IP".
        var tentativasPorMinuto = configuration.GetValue("Seguranca:TentativasLoginPorMinuto", 10);
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(PoliticaLimiteLogin, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    httpContext.Connection.RemoteIpAddress?.ToString() ?? "desconhecido",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = tentativasPorMinuto,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));

            // Endpoints anônimos dos agentes (registro, desafio, autenticação), também por IP.
            // Mais folgado que o login: vários computadores de uma rede podem sair pelo mesmo IP (NAT).
            var requisicoesAgentePorMinuto = configuration.GetValue("Seguranca:RequisicoesAgentePorMinuto", 120);
            options.AddPolicy(PoliticaLimiteAgente, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    httpContext.Connection.RemoteIpAddress?.ToString() ?? "desconhecido",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = requisicoesAgentePorMinuto,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));

            // Terminal remoto: por usuário (o middleware fica depois da autenticação para enxergar quem é).
            // Freio contra script/automação abusando da conta de um técnico, não contra o uso normal.
            var comandosPorMinuto = configuration.GetValue("Seguranca:ComandosPorMinuto", 30);
            options.AddPolicy(PoliticaLimiteComandos, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    httpContext.User.FindFirstValue(JwtTokenService.Claims.Id)
                        ?? httpContext.Connection.RemoteIpAddress?.ToString() ?? "desconhecido",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = comandosPorMinuto,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
        });

        return services;
    }

    private static void ConfigurarEsquemaAgente(IServiceCollection services)
    {
        services.AddMemoryCache();
        services.AddSingleton<DesafiosAgente>();
        services.AddSingleton<ConexoesAgentes>();
        services.AddScoped<AgenteTokenService>();

        services.AddOptions<JwtBearerOptions>(EsquemaAgente)
            .Configure<IOptions<JwtOptions>>((options, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                options.MapInboundClaims = false;

                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Emissor,
                    ValidateAudience = true,
                    ValidAudience = AgenteTokenService.Audiencia,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = AgenteTokenService.CriarChave(jwt.ChaveSecreta),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = AgenteTokenService.Claims.DispositivoId
                };

                options.Events = new JwtBearerEvents
                {
                    // Como no token de usuário: dispositivo revogado perde o acesso mesmo com token ainda válido.
                    OnTokenValidated = async context =>
                    {
                        var repositorio = context.HttpContext.RequestServices.GetRequiredService<IDispositivoRepository>();
                        var sub = context.Principal!.FindFirstValue(AgenteTokenService.Claims.DispositivoId);

                        if (!Guid.TryParse(sub, out var id) || !await repositorio.EstaAtivoAsync(id, context.HttpContext.RequestAborted))
                        {
                            context.Fail("Dispositivo inexistente ou revogado.");
                        }
                    }
                };
            });
    }
}
