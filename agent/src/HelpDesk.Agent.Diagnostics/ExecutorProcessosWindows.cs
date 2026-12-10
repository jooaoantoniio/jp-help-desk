using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Sistema;

namespace HelpDesk.Agent.Diagnostics;

/// <summary>
/// Executa comandos avulsos do terminal remoto (ADR-014):
/// <list type="bullet">
/// <item>PowerShell: <c>powershell.exe -NoProfile -NonInteractive -EncodedCommand</c> (Windows PowerShell 5.1, presente em
/// todas as versões suportadas, inclusive Server Core). O texto vai codificado: nada de escapar aspas.</item>
/// <item>CMD: <c>cmd.exe /d /s /c "..."</c> (/d ignora os comandos AutoRun do registro).</item>
/// </list>
/// Os executáveis vêm do System32 por caminho completo (não dependem do PATH). A entrada padrão é fechada na hora
/// (comando que pede confirmação recebe "fim de arquivo" em vez de ficar parado até o timeout).
/// O processo roda num Job Object: no cancelamento, no timeout e no fim normal, tudo o que ele abriu é encerrado junto.
/// </summary>
/// <remarks>
/// Codificação: sem console (o serviço não tem um), o cmd, o PowerShell 5.1 e os programas de console (ipconfig, ping…)
/// escrevem na página de código OEM do Windows (850 em pt-BR). A saída é lida nela. Forçar UTF-8 no PowerShell
/// estragaria a saída dos programas externos chamados por ele, que o PowerShell decodifica com a mesma configuração.
/// Caracteres fora da página OEM aparecem como "?" (limitação documentada no ADR-014).
/// </remarks>
public sealed partial class ExecutorProcessosWindows : IExecutorProcessos
{
    /// <summary>Depois que o processo principal sai, quanto esperar a saída pendente antes de encerrar o que sobrou.</summary>
    private static readonly TimeSpan EsperaSaidaFinal = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan EsperaEncerramento = TimeSpan.FromSeconds(10);

    /// <summary>Página de código OEM do sistema (a mesma que os programas de console usam sem console).</summary>
    internal static Encoding CodificacaoOem { get; } = ObterCodificacaoOem();

    public async Task<int?> ExecutarAsync(PedidoProcesso pedido, Action<FluxoProcesso, string> aoReceber, CancellationToken cancelamento)
    {
        using var job = new JobObject();
        using var processo = new Process { StartInfo = CriarInicio(pedido) };

        try
        {
            processo.Start();
        }
        catch (Win32Exception e)
        {
            throw new FalhaInicioProcessoException($"Não foi possível iniciar {processo.StartInfo.FileName}: {e.Message}", e);
        }

        try
        {
            job.Atribuir(processo.SafeHandle);
        }
        catch (Win32Exception)
        {
            processo.Kill(entireProcessTree: true);
            throw;
        }

        processo.StandardInput.Close();

        var leituraSaida = LerAsync(processo.StandardOutput, FluxoProcesso.Saida, aoReceber);
        var leituraErro = LerAsync(processo.StandardError, FluxoProcesso.Erro, aoReceber);
        var leituras = Task.WhenAll(leituraSaida, leituraErro);

        try
        {
            await processo.WaitForExitAsync(cancelamento);
        }
        catch (OperationCanceledException) when (cancelamento.IsCancellationRequested)
        {
            job.Encerrar();
            await EsperarAsync(processo.WaitForExitAsync(CancellationToken.None));
            await EsperarAsync(leituras);
            return null;
        }

        // Saiu sozinho. Um processo que ele abriu e que herdou a saída mantém o "cano" aberto: espera um pouco
        // pelo que falta e encerra o restante (nenhum processo do comando fica para trás).
        await Task.WhenAny(leituras, Task.Delay(EsperaSaidaFinal, CancellationToken.None));
        job.Encerrar();
        await EsperarAsync(leituras);

        return processo.ExitCode;
    }

    internal static ProcessStartInfo CriarInicio(PedidoProcesso pedido)
    {
        var inicio = new ProcessStartInfo
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = CodificacaoOem,
            StandardErrorEncoding = CodificacaoOem,
            WorkingDirectory = Environment.SystemDirectory
        };

        switch (pedido.Shell)
        {
            case ShellsComando.PowerShell:
                inicio.FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
                foreach (var argumento in (string[])["-NoLogo", "-NoProfile", "-NonInteractive", "-OutputFormat", "Text", "-EncodedCommand", ScriptCodificado(pedido.Comando)])
                {
                    inicio.ArgumentList.Add(argumento);
                }

                break;

            case ShellsComando.Cmd:
                // /s: o cmd tira só as aspas das pontas e executa o resto como foi digitado (aspas internas intactas).
                inicio.FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe");
                inicio.Arguments = $"/d /s /c \"{pedido.Comando}\"";
                break;

            default:
                throw new FalhaInicioProcessoException($"Interpretador não suportado: {pedido.Shell}.");
        }

        return inicio;
    }

    /// <summary>
    /// Script entregue ao PowerShell em Base64 (UTF-16LE, formato do -EncodedCommand). Antes do comando: sem barra
    /// de progresso (sairia como XML no meio da saída).
    /// </summary>
    internal static string ScriptCodificado(string comando)
    {
        var script = "$ProgressPreference = 'SilentlyContinue'\n" + comando;
        return Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
    }

    private static Encoding ObterCodificacaoOem()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try
        {
            return Encoding.GetEncoding((int)GetOEMCP());
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            return Encoding.GetEncoding(437);
        }
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint GetOEMCP();

    private static async Task LerAsync(StreamReader leitor, FluxoProcesso fluxo, Action<FluxoProcesso, string> aoReceber)
    {
        var buffer = new char[4096];
        int lidos;
        while ((lidos = await leitor.ReadAsync(buffer.AsMemory(), CancellationToken.None)) > 0)
        {
            aoReceber(fluxo, new string(buffer, 0, lidos));
        }
    }

    private static async Task EsperarAsync(Task tarefa)
    {
        try
        {
            await tarefa.WaitAsync(EsperaEncerramento);
        }
        catch (TimeoutException)
        {
            // O job já foi encerrado; um leitor preso não pode segurar o agente.
        }
    }
}
