using System.Diagnostics;
using System.Text;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Sistema;
using HelpDesk.Agent.Diagnostics;

namespace HelpDesk.Agent.Tests.Diagnostics;

/// <summary>
/// Executor real (processos de verdade nesta máquina): saída em UTF-8, código de saída, stderr, aspas, entrada
/// fechada e — o mais importante — nenhum processo do comando sobrevive ao cancelamento ou ao fim.
/// </summary>
public class ExecutorProcessosWindowsTests
{
    private readonly ExecutorProcessosWindows _executor = new();

    // Acentos usados nos testes: só os que existem nas code pages OEM 850 (Windows pt-BR) e 437 (en-US, runner do CI).
    // "ã" e "õ" não existem na 437 e viram "a"/"o" lá (limitação documentada no ADR-014).
    private const string TextoAcentuado = "Código válido: preço é ótimo";

    [Fact]
    public async Task PowerShell_devolve_saida_com_acentos_e_codigo_de_saida()
    {
        var (codigo, saida, _) = await ExecutarAsync(ShellsComando.PowerShell, $"Write-Output '{TextoAcentuado}'; exit 3");

        Assert.Equal(3, codigo);
        Assert.Contains(TextoAcentuado, saida);
    }

    [Fact]
    public async Task PowerShell_repassa_a_saida_de_programas_de_console_com_acentos()
    {
        // ipconfig escreve na página OEM; o PowerShell repassa — "Endereço" (pt-BR) ou "Address" (en-US).
        var (codigo, saida, _) = await ExecutarAsync(ShellsComando.PowerShell, "ipconfig | Select-String 'IPv4' | Select-Object -First 1");

        Assert.Equal(0, codigo);
        Assert.DoesNotContain('\uFFFD', saida);
        Assert.DoesNotContain("CLIXML", saida);
        Assert.Matches("Endereço IPv4|IPv4 Address", saida);
    }

    [Fact]
    public async Task PowerShell_manda_erros_para_o_fluxo_de_erro()
    {
        var (codigo, saida, erro) = await ExecutarAsync(ShellsComando.PowerShell, "Get-Item 'C:\\nao-existe-jphelpdesk'");

        Assert.NotEqual(0, codigo);
        Assert.Contains("nao-existe-jphelpdesk", erro);
        Assert.DoesNotContain("nao-existe-jphelpdesk", saida);
    }

    [Fact]
    public async Task PowerShell_aceita_script_de_varias_linhas_e_aspas_sem_escapar()
    {
        var script = "$a = \"dupla\"\n$b = 'simples'\nWrite-Output \"$a|$b|`\"literal`\"\"";

        var (codigo, saida, _) = await ExecutarAsync(ShellsComando.PowerShell, script);

        Assert.Equal(0, codigo);
        Assert.Contains("dupla|simples|\"literal\"", saida);
    }

    [Fact]
    public async Task PowerShell_aceita_o_maior_comando_permitido()
    {
        var comentario = "# " + new string('x', LimitesComando.MaximoCaracteresComando - 40) + "\n";
        var script = comentario + "Write-Output 'fim'";
        Assert.True(script.Length <= LimitesComando.MaximoCaracteresComando);

        var (codigo, saida, _) = await ExecutarAsync(ShellsComando.PowerShell, script);

        Assert.Equal(0, codigo);
        Assert.Contains("fim", saida);
    }

    [Fact]
    public async Task Cmd_devolve_saida_com_acentos_aspas_intactas_e_codigo()
    {
        var (codigo, saida, _) = await ExecutarAsync(ShellsComando.Cmd, "echo \"preço & código\" & exit /b 5");

        Assert.Equal(5, codigo);
        Assert.Contains("\"preço & código\"", saida);
    }

    [Fact]
    public async Task Entrada_fechada_nao_deixa_o_comando_esperando_digitacao()
    {
        var relogio = Stopwatch.StartNew();

        var (codigo, _, _) = await ExecutarAsync(ShellsComando.Cmd, "set /p resposta=Confirma? & echo depois");

        Assert.NotNull(codigo);
        Assert.True(relogio.Elapsed < TimeSpan.FromSeconds(15), $"Demorou {relogio.Elapsed}.");
    }

    [Fact]
    public async Task Cancelamento_encerra_o_comando_e_os_processos_que_ele_abriu()
    {
        using var cancelamento = new CancellationTokenSource();
        var pid = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var buffer = new StringBuilder();

        // O comando abre um ping separado (neto do agente) e fica esperando.
        var tarefa = _executor.ExecutarAsync(new PedidoProcesso(ShellsComando.PowerShell,
            "$p = Start-Process ping.exe -ArgumentList '-n','120','127.0.0.1' -NoNewWindow -PassThru; Write-Output \"PID=$($p.Id)\"; Start-Sleep 120"),
            (_, texto) =>
            {
                lock (buffer)
                {
                    buffer.Append(texto);
                    var linha = buffer.ToString().Split('\n').FirstOrDefault(l => l.StartsWith("PID=", StringComparison.Ordinal));
                    if (linha is not null && int.TryParse(linha[4..].Trim(), out var id))
                    {
                        pid.TrySetResult(id);
                    }
                }
            },
            cancelamento.Token);

        var filho = await pid.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await cancelamento.CancelAsync();

        Assert.Null(await tarefa.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.True(Encerrado(filho), "O ping aberto pelo comando continuou rodando.");
    }

    [Fact]
    public async Task Processo_deixado_para_tras_e_encerrado_quando_o_comando_termina()
    {
        var (codigo, saida, _) = await ExecutarAsync(ShellsComando.PowerShell,
            "$p = Start-Process ping.exe -ArgumentList '-n','120','127.0.0.1' -NoNewWindow -PassThru; Write-Output \"PID=$($p.Id)\"");

        Assert.Equal(0, codigo);
        var linha = saida.Split('\n').First(l => l.StartsWith("PID=", StringComparison.Ordinal));
        Assert.True(Encerrado(int.Parse(linha[4..].Trim())), "O ping aberto pelo comando continuou rodando.");
    }

    [Fact]
    public void Executaveis_vem_do_System32_por_caminho_completo()
    {
        var ps = ExecutorProcessosWindows.CriarInicio(new PedidoProcesso(ShellsComando.PowerShell, "x"));
        var cmd = ExecutorProcessosWindows.CriarInicio(new PedidoProcesso(ShellsComando.Cmd, "x"));

        Assert.StartsWith(Environment.SystemDirectory, ps.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(Environment.SystemDirectory, cmd.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("-NoProfile", ps.ArgumentList);
        Assert.Contains("-NonInteractive", ps.ArgumentList);
        Assert.StartsWith("/d /s /c", cmd.Arguments, StringComparison.Ordinal);
        Assert.Throws<FalhaInicioProcessoException>(() => ExecutorProcessosWindows.CriarInicio(new PedidoProcesso("BASH", "ls")));
    }

    private async Task<(int? Codigo, string Saida, string Erro)> ExecutarAsync(string shell, string comando)
    {
        var saida = new StringBuilder();
        var erro = new StringBuilder();
        var codigo = await _executor.ExecutarAsync(new PedidoProcesso(shell, comando), (fluxo, texto) =>
        {
            var destino = fluxo == FluxoProcesso.Erro ? erro : saida;
            lock (destino)
            {
                destino.Append(texto);
            }
        }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(60));

        return (codigo, saida.ToString(), erro.ToString());
    }

    private static bool Encerrado(int pid)
    {
        try
        {
            using var processo = Process.GetProcessById(pid);
            return processo.WaitForExit(TimeSpan.FromSeconds(5));
        }
        catch (ArgumentException)
        {
            return true; // já não existe
        }
    }
}
