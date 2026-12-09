using System.Security.Principal;
using HelpDesk.Agent.Communication;
using HelpDesk.Agent.Core.Armazenamento;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Core.Identidade;
using HelpDesk.Agent.Core.Sistema;
using HelpDesk.Agent.Service;
using HelpDesk.Agent.Service.Logging;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging.EventLog;

const string NomeServico = "JpHelpDeskAgent";
const string FonteEventLog = "JP Help Desk Agent";

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    // Serviço Windows começa em C:\Windows\System32: a configuração fica ao lado do executável.
    ContentRootPath = AppContext.BaseDirectory
});

builder.Services.AddWindowsService(o => o.ServiceName = NomeServico);

var opcoes = builder.Configuration.GetSection(OpcoesAgente.Secao).Get<OpcoesAgente>() ?? new OpcoesAgente();
opcoes.DiretorioDados = Environment.ExpandEnvironmentVariables(opcoes.DiretorioDados);

// ---------- Pasta de dados protegida (antes de qualquer log em arquivo) ----------

if (opcoes.ProtegerDiretorioDados)
{
    if (!EhSistemaOuAdministrador())
    {
        Console.Error.WriteLine(
            "O agente precisa rodar como serviço (SYSTEM) ou como administrador para proteger a pasta de dados. " +
            "Para desenvolvimento, use o ambiente Development (Agente:ProtegerDiretorioDados=false).");
        return 1;
    }

    ProtecaoDiretorio.Aplicar(opcoes.DiretorioDados);
}
else
{
    Directory.CreateDirectory(opcoes.DiretorioDados);
}

// ---------- Logs: arquivo local, Event Log (serviço) e servidor ----------

var filaLogs = new FilaLogsRemotos();
builder.Logging.ClearProviders();
builder.Logging.AddProvider(new ArquivoLoggerProvider(Path.Combine(opcoes.DiretorioDados, "logs"), TimeProvider.System));
builder.Logging.AddProvider(new RemotoLoggerProvider(filaLogs, TimeProvider.System));

if (WindowsServiceHelpers.IsWindowsService())
{
    // Só avisos e erros no Visualizador de Eventos (Aplicativo > "JP Help Desk Agent").
    builder.Logging.AddEventLog(s => { s.SourceName = FonteEventLog; s.LogName = "Application"; });
    builder.Logging.AddFilter<EventLogLoggerProvider>(null, LogLevel.Warning);
}
else
{
    builder.Logging.AddSimpleConsole(o => o.TimestampFormat = "HH:mm:ss ");
}

// ---------- Dependências ----------

builder.Services.AddSingleton(opcoes);
builder.Services.AddSingleton(filaLogs);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IFonteConfiguracao>(new ArquivoConfiguracao(Path.Combine(opcoes.DiretorioDados, ArquivoConfiguracao.NomeArquivo)));
builder.Services.AddSingleton<IRepositorioEstado>(new ArquivoEstado(Path.Combine(opcoes.DiretorioDados, ArquivoEstado.NomeArquivo)));
builder.Services.AddSingleton<IProvedorChave>(new ProvedorChaveCng(opcoes.NomeChave, opcoes.ChaveDeMaquina));
builder.Services.AddSingleton<IInformacoesSistema>(new InformacoesWindows(Versao.Atual));
builder.Services.AddSingleton<ITransporteAgente, TransportePadrao>();
builder.Services.AddSingleton<AgenteRuntime>();
builder.Services.AddHostedService<AgenteWorker>();

await builder.Build().RunAsync();
return 0;

static bool EhSistemaOuAdministrador()
{
    using var identidade = WindowsIdentity.GetCurrent();
    return identidade.IsSystem || new WindowsPrincipal(identidade).IsInRole(WindowsBuiltInRole.Administrator);
}
