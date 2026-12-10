using System.Threading.Channels;
using HelpDesk.Agent.Communication;
using HelpDesk.Agent.Core.Armazenamento;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Sistema;
using Microsoft.Extensions.Logging.Abstractions;

namespace HelpDesk.Agent.Tests.Communication;

/// <summary>
/// Decisões do terminal remoto no agente (Fase 3): trava local, limites, um comando por vez, saída, timeout,
/// cancelamento e queda do canal. O processo é falso aqui; o real está em ExecutorProcessosWindowsTests.
/// </summary>
public class TerminalRemotoTests
{
    private static readonly TimeSpan Espera = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Executa_envia_a_saida_e_depois_o_resultado()
    {
        var executor = new ExecutorDeTeste((_, escrever, _) =>
        {
            escrever(FluxoProcesso.Saida, "linha 1\r\n");
            escrever(FluxoProcesso.Erro, "aviso\r\n");
            escrever(FluxoProcesso.Saida, "linha 2\r\n");
            return Task.FromResult<int?>(3);
        });
        var (terminal, canal) = Criar(executor);

        terminal.Receber(Comando("Get-Date"), canal, CancellationToken.None);
        var fim = await canal.Fim.WaitAsync(Espera);

        Assert.Equal(StatusFinalComando.Concluido, fim.Status);
        Assert.Equal(3, fim.CodigoSaida);
        Assert.False(fim.SaidaTruncada);
        Assert.Equal("linha 1\r\nlinha 2\r\n", canal.Texto(FluxosSaida.Saida));
        Assert.Equal("aviso\r\n", canal.Texto(FluxosSaida.Erro));
        Assert.Equal(Enumerable.Range(0, canal.Saidas.Count), canal.Saidas.Select(s => s.Sequencia));
        Assert.Equal([new PedidoProcesso(ShellsComando.PowerShell, "Get-Date")], executor.Pedidos);
    }

    [Fact]
    public async Task Trava_local_desligada_recusa_sem_executar()
    {
        var executor = new ExecutorDeTeste();
        var (terminal, canal) = Criar(executor, liberado: false);

        terminal.Receber(Comando("whoami"), canal, CancellationToken.None);
        var fim = await canal.Fim.WaitAsync(Espera);

        Assert.Equal(StatusFinalComando.Recusado, fim.Status);
        Assert.Contains("não está liberado", fim.Mensagem);
        Assert.Empty(executor.Pedidos);
        Assert.Empty(canal.Iniciados); // nem chega a avisar o início
    }

    [Fact]
    public void Configuracao_ilegivel_conta_como_travado()
    {
        var terminal = new TerminalRemoto(new ConfiguracaoQuebrada(), new ExecutorDeTeste(), TimeProvider.System, NullLogger<TerminalRemoto>.Instance);

        Assert.False(terminal.Liberado());
    }

    [Theory]
    [InlineData("BASH", "ls", 60)]
    [InlineData(ShellsComando.Cmd, "echo 1\r\necho 2", 60)]
    [InlineData(ShellsComando.PowerShell, "Get-Date", 4)]
    [InlineData(ShellsComando.PowerShell, "Get-Date", 601)]
    [InlineData(ShellsComando.PowerShell, "   ", 60)]
    public async Task Pedido_fora_dos_limites_e_recusado_tambem_no_agente(string shell, string texto, int timeout)
    {
        var executor = new ExecutorDeTeste();
        var (terminal, canal) = Criar(executor);

        terminal.Receber(new ComandoRemotoAgente(Guid.NewGuid(), shell, texto, timeout), canal, CancellationToken.None);

        Assert.Equal(StatusFinalComando.Recusado, (await canal.Fim.WaitAsync(Espera)).Status);
        Assert.Empty(executor.Pedidos);
    }

    [Fact]
    public async Task Comando_maior_que_o_limite_e_recusado()
    {
        var executor = new ExecutorDeTeste();
        var (terminal, canal) = Criar(executor);

        terminal.Receber(Comando(new string('a', LimitesComando.MaximoCaracteresComando + 1)), canal, CancellationToken.None);

        Assert.Equal(StatusFinalComando.Recusado, (await canal.Fim.WaitAsync(Espera)).Status);
    }

    [Fact]
    public async Task Cancelamento_do_tecnico_encerra_o_processo()
    {
        var executor = new ExecutorDeTeste((_, escrever, ct) =>
        {
            escrever(FluxoProcesso.Saida, "rodando\r\n");
            return ExecutorDeTeste.AteCancelar(ct);
        });
        var (terminal, canal) = Criar(executor);
        var comando = Comando("ping -t 127.0.0.1");

        terminal.Receber(comando, canal, CancellationToken.None);
        await Esperar(() => canal.Saidas.Count > 0);
        terminal.Cancelar(Guid.NewGuid()); // outro ID: ignorado
        terminal.Cancelar(comando.ComandoId);

        var fim = await canal.Fim.WaitAsync(Espera);
        Assert.Equal(StatusFinalComando.Cancelado, fim.Status);
        Assert.Null(fim.CodigoSaida);
        Assert.Equal("rodando\r\n", canal.Texto(FluxosSaida.Saida));
    }

    [Fact]
    public async Task Tempo_limite_encerra_o_processo()
    {
        var relogio = new RelogioManual();
        var executor = new ExecutorDeTeste((_, _, ct) => ExecutorDeTeste.AteCancelar(ct));
        var (terminal, canal) = Criar(executor, relogio: relogio);

        terminal.Receber(Comando("Start-Sleep 999", timeout: 30), canal, CancellationToken.None);
        await Esperar(() => executor.Pedidos.Count == 1);
        relogio.DispararTimers();

        var fim = await canal.Fim.WaitAsync(Espera);
        Assert.Equal(StatusFinalComando.TempoEsgotado, fim.Status);
        Assert.Contains("30 s", fim.Mensagem);
    }

    [Fact]
    public async Task Queda_do_canal_encerra_o_processo_sem_avisar_o_fim()
    {
        var processoEncerrado = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = new ExecutorDeTeste(async (_, _, ct) =>
        {
            var codigo = await ExecutorDeTeste.AteCancelar(ct);
            processoEncerrado.TrySetResult();
            return codigo;
        });
        var (terminal, canal) = Criar(executor);
        using var conexao = new CancellationTokenSource();

        terminal.Receber(Comando("ping -t 127.0.0.1"), canal, conexao.Token);
        await Esperar(() => executor.Pedidos.Count == 1);
        await conexao.CancelAsync();

        await processoEncerrado.Task.WaitAsync(Espera);
        await terminal.AguardarAsync();
        Assert.Empty(canal.Finalizacoes); // o servidor marca como interrompido
    }

    [Fact]
    public async Task Falha_ao_enviar_a_saida_encerra_o_processo()
    {
        var processoEncerrado = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var executor = new ExecutorDeTeste(async (_, escrever, ct) =>
        {
            escrever(FluxoProcesso.Saida, "x");
            var codigo = await ExecutorDeTeste.AteCancelar(ct);
            processoEncerrado.TrySetResult();
            return codigo;
        });
        var (terminal, canal) = Criar(executor);
        canal.FalharSaida = true;

        terminal.Receber(Comando("ping -t 127.0.0.1"), canal, CancellationToken.None);

        await processoEncerrado.Task.WaitAsync(Espera);
    }

    [Fact]
    public async Task Servidor_que_nao_quer_mais_o_comando_impede_a_execucao()
    {
        var executor = new ExecutorDeTeste();
        var (terminal, canal) = Criar(executor);
        canal.AceitarInicio = false;

        terminal.Receber(Comando("whoami"), canal, CancellationToken.None);
        await Esperar(() => canal.Iniciados.Count == 1);
        await terminal.AguardarAsync();

        Assert.Empty(executor.Pedidos);
        Assert.Empty(canal.Finalizacoes);
    }

    [Fact]
    public async Task Um_comando_por_vez()
    {
        var executor = new ExecutorDeTeste((_, _, ct) => ExecutorDeTeste.AteCancelar(ct));
        var (terminal, canal) = Criar(executor);
        var primeiro = Comando("ping -t 127.0.0.1");
        var segundo = Comando("whoami");

        terminal.Receber(primeiro, canal, CancellationToken.None);
        await Esperar(() => executor.Pedidos.Count == 1);
        terminal.Receber(segundo, canal, CancellationToken.None);

        var recusa = await canal.Fim.WaitAsync(Espera);
        Assert.Equal(segundo.ComandoId, recusa.ComandoId);
        Assert.Equal(StatusFinalComando.Recusado, recusa.Status);
        Assert.Single(executor.Pedidos);

        terminal.Cancelar(primeiro.ComandoId);
        await terminal.AguardarAsync();
    }

    [Fact]
    public async Task Saida_acima_do_limite_e_cortada_e_marcada()
    {
        var executor = new ExecutorDeTeste((_, escrever, _) =>
        {
            var bloco = new string('x', 100_000);
            for (var i = 0; i < 12; i++)
            {
                escrever(FluxoProcesso.Saida, bloco);
            }

            return Task.FromResult<int?>(0);
        });
        var (terminal, canal) = Criar(executor);

        terminal.Receber(Comando("dir /s C:\\", ShellsComando.Cmd), canal, CancellationToken.None);
        var fim = await canal.Fim.WaitAsync(Espera);

        Assert.True(fim.SaidaTruncada);
        Assert.Equal(LimitesComando.MaximoCaracteresSaida, canal.Texto(FluxosSaida.Saida).Length);
        Assert.All(canal.Saidas, s => Assert.True(s.Texto.Length <= LimitesComando.MaximoCaracteresPorTrecho));
    }

    [Fact]
    public async Task Processo_que_nao_inicia_termina_como_falha()
    {
        var executor = new ExecutorDeTeste((_, _, _) => throw new FalhaInicioProcessoException("powershell.exe não encontrado"));
        var (terminal, canal) = Criar(executor);

        terminal.Receber(Comando("Get-Date"), canal, CancellationToken.None);
        var fim = await canal.Fim.WaitAsync(Espera);

        Assert.Equal(StatusFinalComando.Falhou, fim.Status);
        Assert.Equal("powershell.exe não encontrado", fim.Mensagem);
    }

    [Fact]
    public void Agrupa_pedacos_do_mesmo_fluxo_em_trechos_de_ate_8000()
    {
        var canal = Channel.CreateUnbounded<(FluxoProcesso, string)>();
        canal.Writer.TryWrite((FluxoProcesso.Saida, "a"));
        canal.Writer.TryWrite((FluxoProcesso.Saida, "b"));
        canal.Writer.TryWrite((FluxoProcesso.Erro, "e"));
        canal.Writer.TryWrite((FluxoProcesso.Saida, new string('x', 8001)));

        var trechos = TerminalRemoto.Agrupar(canal.Reader).ToList();

        Assert.Equal(
            [(FluxosSaida.Saida, 2), (FluxosSaida.Erro, 1), (FluxosSaida.Saida, 8000), (FluxosSaida.Saida, 1)],
            trechos.Select(t => (t.Fluxo, t.Texto.Length)));
        Assert.Equal("ab", trechos[0].Texto);
    }

    // ---------- Apoio ----------

    private static (TerminalRemoto, CanalComandosDeTeste) Criar(ExecutorDeTeste executor, bool liberado = true, TimeProvider? relogio = null)
    {
        var configuracao = new ConfiguracaoEmMemoria("https://helpdesk.empresa.com/", null);
        configuracao.Atual = configuracao.Atual with { TerminalRemoto = liberado };
        TerminalRemoto.IntervaloEnvio = TimeSpan.FromMilliseconds(10);
        return (new TerminalRemoto(configuracao, executor, relogio ?? TimeProvider.System, NullLogger<TerminalRemoto>.Instance),
            new CanalComandosDeTeste());
    }

    private static ComandoRemotoAgente Comando(string texto, string shell = ShellsComando.PowerShell, int timeout = 60) =>
        new(Guid.NewGuid(), shell, texto, timeout);

    private static async Task Esperar(Func<bool> condicao)
    {
        var limite = DateTime.UtcNow + Espera;
        while (!condicao())
        {
            Assert.True(DateTime.UtcNow < limite, "A condição não foi atendida a tempo.");
            await Task.Delay(10);
        }
    }

    private sealed class ConfiguracaoQuebrada : IFonteConfiguracao
    {
        public ConfiguracaoAgente Ler() => throw new ConfiguracaoInvalidaException("agent.json corrompido");

        public void RemoverTokenRegistro()
        {
        }
    }
}
