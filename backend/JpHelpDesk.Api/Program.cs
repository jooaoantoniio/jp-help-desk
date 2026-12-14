using System.Text.Json;
using System.Text.Json.Serialization;
using JpHelpDesk.Api.Data;
using JpHelpDesk.Api.Data.Seed;
using JpHelpDesk.Api.Exceptions;
using JpHelpDesk.Api.Hubs;
using JpHelpDesk.Api.Infrastructure.Authentication;
using JpHelpDesk.Api.Infrastructure.ErrorHandling;
using JpHelpDesk.Api.Infrastructure.ModelBinding;
using JpHelpDesk.Api.Infrastructure.OpenApi;
using JpHelpDesk.Api.Repositories;
using JpHelpDesk.Api.Services;
using JpHelpDesk.Api.Services.Agentes;
using JpHelpDesk.Api.Services.Security;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// ---------- Serviços (injeção de dependência) ----------

// Enums trafegam no JSON como texto UPPER_SNAKE_CASE (ex.: "EM_ATENDIMENTO"), iguais ao banco.
// Números não são aceitos, para evitar valores inválidos como "perfil": 99.
var enumConverter = new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper, allowIntegerValues: false);

builder.Services.AddControllers(options =>
    {
        // Enums na query string/rota no mesmo formato do JSON (ex.: ?status=EM_ATENDIMENTO).
        options.ModelBinderProviders.Insert(0, new UpperSnakeCaseEnumModelBinderProvider());

        // A API só responde JSON: sem o formatter de texto, o OpenAPI também deixa de anunciar "text/plain".
        options.OutputFormatters.RemoveType<StringOutputFormatter>();
    })
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(enumConverter))
    // Erros de validação (400) em português, com os nomes de campo do JSON e sem expor tipos internos.
    .ConfigurarRespostasDeValidacao();

// O gerador do OpenAPI lê estas opções para descrever os enums no Swagger.
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(enumConverter));

// Banco de dados: a connection string vem da configuração do ambiente
// (appsettings.Development.json em dev; variável de ambiente em produção).
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' não configurada.");

builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString));

// Relógio do sistema injetável: facilita testar código que depende de data/hora.
builder.Services.AddSingleton(TimeProvider.System);

// Segurança: hash de senha (sem estado, pode ser Singleton).
builder.Services.AddSingleton<ISenhaHasher, BCryptSenhaHasher>();

// Autenticação JWT, autorização (protegido por padrão), usuário atual e limite de tentativas de login.
builder.Services.AddJwtAuthentication(builder.Configuration);
builder.Services.AddScoped<IAuthService, AuthService>();

// Repositórios e serviços (Scoped = uma instância por requisição HTTP).
builder.Services.AddScoped<ICategoriaRepository, CategoriaRepository>();
builder.Services.AddScoped<ICategoriaService, CategoriaService>();
builder.Services.AddScoped<IUsuarioRepository, UsuarioRepository>();
builder.Services.AddScoped<IUsuarioService, UsuarioService>();
builder.Services.AddScoped<IChamadoRepository, ChamadoRepository>();
builder.Services.AddScoped<IChamadoService, ChamadoService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();

// Remote Management: dispositivos (Windows Agent), tokens de instalação, auditoria e canal WSS (SignalR).
builder.Services.AddScoped<IDispositivoRepository, DispositivoRepository>();
builder.Services.AddScoped<ITokenRegistroRepository, TokenRegistroRepository>();
builder.Services.AddScoped<IAuditoriaRepository, AuditoriaRepository>();
builder.Services.AddScoped<IAuditoriaService, AuditoriaService>();
builder.Services.AddScoped<IConsultaAuditoriaService, ConsultaAuditoriaService>();
builder.Services.AddScoped<IAgenteService, AgenteService>();
builder.Services.AddScoped<IDispositivoService, DispositivoService>();
builder.Services.AddScoped<IInventarioRepository, InventarioRepository>();
builder.Services.AddScoped<IInventarioService, InventarioService>();
builder.Services.AddScoped<IComandoRepository, ComandoRepository>();
builder.Services.AddScoped<IPermissaoTerminalService, PermissaoTerminalService>();
builder.Services.AddScoped<IPermissaoAcessoNaoAssistidoService, PermissaoAcessoNaoAssistidoService>();
builder.Services.AddScoped<IComandoRemotoService, ComandoRemotoService>();
builder.Services.AddScoped<IPermissaoGerenciamentoService, PermissaoGerenciamentoService>();
builder.Services.AddScoped<IGerenciamentoRemotoService, GerenciamentoRemotoService>();
builder.Services.AddSingleton<PedidosAgente>();
builder.Services.AddScoped<IPermissaoTransferenciaService, PermissaoTransferenciaService>();
builder.Services.AddScoped<IArquivosRemotosService, ArquivosRemotosService>();
builder.Services.AddScoped<IMetricaRepository, MetricaRepository>();
builder.Services.AddScoped<IMetricasService, MetricasService>();
builder.Services.AddHostedService<LimpezaMetricas>();
builder.Services.AddScoped<IAlertaRepository, AlertaRepository>();
builder.Services.AddScoped<IAlertasService, AlertasService>();
builder.Services.AddScoped<IAvaliacaoAlertas, AvaliacaoAlertas>();
builder.Services.AddSingleton<ILeitorServicos, LeitorServicosPeloAgente>();
builder.Services.AddHostedService<AvaliadorAlertas>();
builder.Services.Configure<AcessoRemotoOptions>(builder.Configuration.GetSection(AcessoRemotoOptions.Secao));
builder.Services.AddSingleton<ServidoresIce>();
builder.Services.AddScoped<ISessaoRemotaRepository, SessaoRemotaRepository>();
builder.Services.AddScoped<ISessaoRemotaService, SessaoRemotaService>();
builder.Services.AddSignalR(options =>
    {
        // O agente envia ping a cada 15 s; sem nenhuma mensagem em 30 s a conexão é dada como caída
        // (é isso que faz o status virar "offline" quando a rede do computador cai).
        options.KeepAliveInterval = TimeSpan.FromSeconds(15);
        options.ClientTimeoutInterval = TimeSpan.FromSeconds(30);
        options.MaximumReceiveMessageSize = 64 * 1024;
        options.EnableDetailedErrors = false;
    })
    .AddJsonProtocol(options => options.PayloadSerializerOptions.Converters.Add(enumConverter))
    // Só o canal dos agentes (autenticados e revogáveis) aceita mensagens maiores: a lista de processos de um servidor
    // passa de 64 KB (ADR-020). O hub dos técnicos continua com 64 KB.
    .AddHubOptions<AgentesHub>(options => options.MaximumReceiveMessageSize = 512 * 1024);

// Seed de dados de desenvolvimento.
builder.Services.Configure<SeedOptions>(builder.Configuration.GetSection(SeedOptions.Secao));
builder.Services.AddScoped<DatabaseSeeder>();

// Erros retornados no formato padrão ProblemDetails (RFC 9457), com título e detalhe em português.
builder.Services.AddRespostasDeErro();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// Documento OpenAPI nativo do .NET (servido em /openapi/v1.json).
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info.Title = "JP Help Desk API";
        document.Info.Version = "v1";
        document.Info.Description = "API REST para gerenciamento de chamados de suporte técnico.";
        return Task.CompletedTask;
    });

    // Botão "Authorize" do Swagger para enviar o token JWT.
    options.AddDocumentTransformer<BearerSecuritySchemeTransformer>();

    // Sucesso em application/json e erros em application/problem+json, como a API responde de fato.
    options.AddOperationTransformer<TiposDeConteudoTransformer>();
});

var app = builder.Build();

// ---------- Inicialização ----------

// Em contêiner não há um "dotnet ef database update" manual: o docker-compose liga esta opção
// para a API criar/atualizar o banco ao subir. Desligada por padrão.
if (app.Configuration.GetValue<bool>("Banco:AplicarMigracoesNaInicializacao"))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
}

if (app.Environment.IsDevelopment())
{
    // Fora de uma requisição não existe escopo: criamos um para usar serviços Scoped.
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync();
}

// ---------- Pipeline HTTP (a ordem dos middlewares importa) ----------

// Primeiro da fila: captura exceções de todos os middlewares seguintes.
app.UseExceptionHandler();
// Respostas de erro sem corpo (ex.: 404 de rota inexistente) também viram ProblemDetails.
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    // A documentação é pública em desenvolvimento (a política padrão exige login).
    app.MapOpenApi().AllowAnonymous();

    // Interface do Swagger lendo o documento OpenAPI gerado acima.
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "JP Help Desk API v1");
        options.DocumentTitle = "JP Help Desk API";
    });
}

app.UseHttpsRedirection();

// Autenticação (quem é você?) sempre antes da autorização (o que você pode fazer?).
app.UseAuthentication();

// Depois da autenticação: o limite de comandos do terminal é por usuário (os demais são por IP).
app.UseRateLimiter();

app.UseAuthorization();

app.MapControllers();

// Canal WSS dos agentes. Só WebSocket: o agente é um cliente .NET moderno, sem necessidade
// de fallback para long polling/SSE (menos superfície exposta).
app.MapHub<AgentesHub>(AgentesHub.Rota, options =>
    options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets);

// Acesso remoto do técnico (navegador): sinalização WebRTC. Também só WebSocket. Quando o token do usuário expira,
// a conexão fecha (e a sessão remota termina): ninguém continua vendo uma tela com uma credencial vencida.
app.MapHub<AcessoRemotoHub>(AcessoRemotoHub.Rota, options =>
{
    options.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets;
    options.CloseOnAuthenticationExpiration = true;
});

app.Run();
