using System.Security.Principal;
using HelpDesk.Agent.Communication;
using HelpDesk.Agent.Core.Armazenamento;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Core.Identidade;
using HelpDesk.Agent.Core.Sistema;
using HelpDesk.Agent.Diagnostics;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Inventory;
using HelpDesk.Agent.Management;
using HelpDesk.Agent.RemoteAccess;
using HelpDesk.Agent.Service;
using HelpDesk.Agent.Service.Instalacao;
using HelpDesk.Agent.Service.Logging;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging.EventLog;

const string NomeServico = "JpHelpDeskAgent";
const string FonteEventLog = "JP Help Desk Agent";

// ---------- Acesso remoto: "JpHelpDesk.Agent.exe sessao-helper <pipe>" (aberto pelo serviço na sessão do usuário) ----------
// Antes de tudo: o helper não lê configuração, não grava logs nem acessa a rede; fala só com o serviço pelo pipe.

if (args.Length > 0 && args[0] == ComandoSessaoHelper.Comando)
{
    return await ComandoSessaoHelper.ExecutarAsync(args);
}

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    // Serviço Windows começa em C:\Windows\System32: a configuração fica ao lado do executável.
    ContentRootPath = AppContext.BaseDirectory
});

builder.Services.AddWindowsService(o => o.ServiceName = NomeServico);

var opcoes = builder.Configuration.GetSection(OpcoesAgente.Secao).Get<OpcoesAgente>() ?? new OpcoesAgente();
opcoes.DiretorioDados = Environment.ExpandEnvironmentVariables(opcoes.DiretorioDados);
var provedorChave = new ProvedorChaveCng(opcoes.NomeChave, opcoes.ChaveDeMaquina);

// ---------- Desinstalação: "JpHelpDesk.Agent.exe remover-dados" (chamado pelo MSI) ----------

if (args.Length > 0 && args[0] == RemocaoAgente.Comando)
{
    if (opcoes.ChaveDeMaquina && !EhSistemaOuAdministrador())
    {
        Console.Error.WriteLine("remover-dados exige administrador.");
        return 1;
    }

    // Ctrl+Alt+Del remoto: a política do Windows foi ligada junto com a trava do não assistido; sai com o agente.
    if (opcoes.ProtegerDiretorioDados)
    {
        PoliticaAcessoNaoAssistido.AoDesinstalar(Path.Combine(opcoes.DiretorioDados, ArquivoConfiguracao.NomeArquivo),
            PoliticaCtrlAltDel.DaMaquina(), Console.Out);
    }

    return RemocaoAgente.Executar(provedorChave, opcoes.DiretorioDados, Console.Out);
}

// ---------- Instalação: "JpHelpDesk.Agent.exe configurar --servidor <url> --token <token>" (chamado pelo MSI) ----------

if (args.Length > 0 && args[0] == ComandoConfigurar.Comando)
{
    if (opcoes.ProtegerDiretorioDados && !EhSistemaOuAdministrador())
    {
        Console.Error.WriteLine("configurar exige administrador.");
        return 1;
    }

    try
    {
        if (opcoes.ProtegerDiretorioDados)
        {
            ProtecaoDiretorio.Aplicar(opcoes.DiretorioDados);
        }

        var dados = ComandoConfigurar.Interpretar(args);
        ConfiguracaoInstalador.Aplicar(
            dados,
            Path.Combine(opcoes.DiretorioDados, ArquivoConfiguracao.NomeArquivo),
            opcoes.PermitirHttpLocal);

        // Ctrl+Alt+Del remoto só com a trava do não assistido (ADR-018, 4b). Omitida: mantém como está.
        if (opcoes.ProtegerDiretorioDados && dados.AcessoNaoAssistido is { } naoAssistido)
        {
            PoliticaCtrlAltDel.DaMaquina().Aplicar(naoAssistido);
        }
        return 0;
    }
    catch (Exception e) when (e is ConfiguracaoInvalidaException or IOException or UnauthorizedAccessException)
    {
        // O MSI não registra a saída deste comando (o token passa por ele). O endereço já foi conferido
        // pelo "validar", que é registrado; aqui sobram falhas de disco/permissão. A instalação é desfeita.
        Console.Error.WriteLine("Instalação recusada: " + e.Message);
        return 1;
    }
}

if (args.Length > 0 && args[0] == ComandoConfigurar.ComandoValidar)
{
    return ComandoConfigurar.Validar(args, opcoes.PermitirHttpLocal, Console.Out);
}

// ---------- Trava local do terminal remoto: "JpHelpDesk.Agent.exe terminal-remoto habilitar|desabilitar|status" ----------

if (args.Length > 0 && args[0] == ComandoTerminalRemoto.Comando)
{
    if (opcoes.ProtegerDiretorioDados && !EhSistemaOuAdministrador())
    {
        Console.Error.WriteLine("terminal-remoto exige administrador.");
        return 1;
    }

    return ComandoTerminalRemoto.Executar(args, Path.Combine(opcoes.DiretorioDados, ArquivoConfiguracao.NomeArquivo), Console.Out);
}

// ---------- Trava local de arquivos: "JpHelpDesk.Agent.exe transferencia-arquivos habilitar|desabilitar|status" ----------

if (args.Length > 0 && args[0] == ComandoTransferenciaArquivos.Comando)
{
    if (opcoes.ProtegerDiretorioDados && !EhSistemaOuAdministrador())
    {
        Console.Error.WriteLine("transferencia-arquivos exige administrador.");
        return 1;
    }

    return ComandoTransferenciaArquivos.Executar(args, Path.Combine(opcoes.DiretorioDados, ArquivoConfiguracao.NomeArquivo), Console.Out);
}

// ---------- Trava local de processos e serviços: "JpHelpDesk.Agent.exe gerenciamento-remoto habilitar|desabilitar|status" ----------

if (args.Length > 0 && args[0] == ComandoGerenciamentoRemoto.Comando)
{
    if (opcoes.ProtegerDiretorioDados && !EhSistemaOuAdministrador())
    {
        Console.Error.WriteLine("gerenciamento-remoto exige administrador.");
        return 1;
    }

    return ComandoGerenciamentoRemoto.Executar(args, Path.Combine(opcoes.DiretorioDados, ArquivoConfiguracao.NomeArquivo), Console.Out);
}

// ---------- Trava local do acesso não assistido: "JpHelpDesk.Agent.exe acesso-nao-assistido habilitar|desabilitar|status" ----------

if (args.Length > 0 && args[0] == ComandoAcessoNaoAssistido.Comando)
{
    if (opcoes.ProtegerDiretorioDados && !EhSistemaOuAdministrador())
    {
        Console.Error.WriteLine("acesso-nao-assistido exige administrador.");
        return 1;
    }

    // Em desenvolvimento (pasta não protegida) a política do Windows não é tocada.
    return ComandoAcessoNaoAssistido.Executar(args, Path.Combine(opcoes.DiretorioDados, ArquivoConfiguracao.NomeArquivo), Console.Out,
        opcoes.ProtegerDiretorioDados ? PoliticaCtrlAltDel.DaMaquina() : null);
}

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

    // Terminal remoto: cada comando executado também fica no Visualizador de Eventos — trilha na própria máquina,
    // independente do servidor.
    builder.Logging.AddFilter<EventLogLoggerProvider>(typeof(TerminalRemoto).FullName, LogLevel.Information);

    // Acesso remoto: pedido, resposta do usuário, início e fim de cada sessão.
    builder.Logging.AddFilter<EventLogLoggerProvider>(typeof(AcessoRemoto).FullName, LogLevel.Information);

    // Processos e serviços: cada ação (encerrar, iniciar, parar, reiniciar) e o resultado.
    builder.Logging.AddFilter<EventLogLoggerProvider>(typeof(GerenciamentoRemoto).FullName, LogLevel.Information);

    // Arquivos: cada pasta listada e cada cópia (início; fim com tamanho e SHA-256).
    builder.Logging.AddFilter<EventLogLoggerProvider>(typeof(TransferenciaArquivos).FullName, LogLevel.Information);
}
else
{
    builder.Logging.AddSimpleConsole(o => o.TimestampFormat = "HH:mm:ss ");
}

// ---------- Dependências ----------

builder.Services.AddSingleton(opcoes);
builder.Services.AddSingleton(filaLogs);
builder.Services.AddSingleton<FilaMetricas>();
builder.Services.AddSingleton<IMedidorRecursos, MedidorRecursosWindows>();
builder.Services.AddSingleton<AmostradorMetricas>();
builder.Services.AddSingleton(TimeProvider.System);
var caminhoConfiguracao = Path.Combine(opcoes.DiretorioDados, ArquivoConfiguracao.NomeArquivo);
builder.Services.AddSingleton<IFonteConfiguracao>(new ArquivoConfiguracao(caminhoConfiguracao));
builder.Services.AddSingleton<IRepositorioEstado>(new ArquivoEstado(Path.Combine(opcoes.DiretorioDados, ArquivoEstado.NomeArquivo)));
builder.Services.AddSingleton<IProvedorChave>(provedorChave);
builder.Services.AddSingleton<IInformacoesSistema>(new InformacoesWindows(Versao.Atual));
builder.Services.AddSingleton<IColetorInventario, ColetorInventarioWindows>();
builder.Services.AddSingleton<IExecutorProcessos, ExecutorProcessosWindows>();
builder.Services.AddSingleton<TerminalRemoto>();
builder.Services.AddSingleton<TravaAcessoNaoAssistido>();
builder.Services.AddSingleton<TravaGerenciamentoRemoto>();
builder.Services.AddSingleton<IGerenciadorSistema>(new GerenciadorWindows(NomeServico));
builder.Services.AddSingleton<GerenciamentoRemoto>();
builder.Services.AddSingleton<TravaTransferenciaArquivos>();
builder.Services.AddSingleton<IArquivosSistema>(ArquivosWindows.ParaOServico(opcoes.DiretorioDados));
builder.Services.AddSingleton<TransferenciaArquivos>();
builder.Services.AddSingleton<IAmbienteSessao, AmbienteSessaoWindows>();
builder.Services.AddSingleton<ILancadorHelper>(new LancadorHelperWindows(
    Environment.ProcessPath ?? throw new InvalidOperationException("Caminho do executável do agente desconhecido.")));
builder.Services.AddSingleton<ICtrlAltDel>(new CtrlAltDelWindows(PoliticaCtrlAltDel.DaMaquina()));
builder.Services.AddSingleton<Func<SessaoRemotaAgente, IConexaoVideo>>(sp =>
{
    var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger<ConexaoWebRtc>();
    return pedido => new ConexaoWebRtc(pedido.SessaoId, pedido.ServidoresIce, logger, pedido.Controle);
});
builder.Services.AddSingleton<IAcessoRemoto, AcessoRemoto>();
builder.Services.AddSingleton<ITransporteAgente, TransportePadrao>();
builder.Services.AddSingleton<AgenteRuntime>();
builder.Services.AddHostedService<AgenteWorker>();

var host = builder.Build();

await host.RunAsync();
return 0;

static bool EhSistemaOuAdministrador()
{
    using var identidade = WindowsIdentity.GetCurrent();
    return identidade.IsSystem || new WindowsPrincipal(identidade).IsInRole(WindowsBuiltInRole.Administrator);
}
