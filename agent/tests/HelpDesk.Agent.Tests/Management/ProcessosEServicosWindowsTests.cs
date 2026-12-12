using System.Diagnostics;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Management;

namespace HelpDesk.Agent.Tests.Management;

/// <summary>
/// Processos e serviços de verdade nesta máquina (ADR-020). Os testes só encerram processos que eles mesmos abriram e
/// não param nenhum serviço real: o caminho de parar/reiniciar é coberto pelo orquestrador e pelo teste instalado.
/// </summary>
public sealed class ProcessosEServicosWindowsTests
{
    private readonly ProcessosWindows _processos = new("JpHelpDesk.Agent.exe");

    private static Process AbrirPing()
    {
        var processo = Process.Start(new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true
        })!;
        return processo;
    }

    [Fact]
    public void Lista_traz_este_processo_com_sessao_conta_memoria_e_inicio()
    {
        var lista = _processos.Listar(CancellationToken.None);

        var eu = Assert.Single(lista, p => p.Pid == Environment.ProcessId);
        using var atual = Process.GetCurrentProcess();
        Assert.Equal(atual.ProcessName + ".exe", eu.Nome, ignoreCase: true);
        Assert.Equal(atual.SessionId, eu.SessaoId);
        Assert.Equal(Environment.UserDomainName + "\\" + Environment.UserName, eu.Usuario, ignoreCase: true);
        Assert.True(eu.MemoriaBytes > 1_000_000);
        Assert.NotNull(eu.IniciadoEm);
        Assert.InRange(eu.IniciadoEm!.Value, DateTimeOffset.UtcNow.AddHours(-2), DateTimeOffset.UtcNow);
        Assert.Contains(lista, p => p.Nome.Equals("csrss.exe", StringComparison.OrdinalIgnoreCase));
        Assert.All(lista, p => Assert.InRange(p.CpuPercentual, 0, 100));
        Assert.DoesNotContain(lista, p => p.Pid == 0); // ocioso do sistema: a "CPU" dele é o tempo livre
        Assert.All(lista, p => Assert.False(string.IsNullOrEmpty(p.Nome)));
    }

    [Fact]
    public void Cpu_de_um_processo_ocupado_aparece_na_lista()
    {
        using var parar = new CancellationTokenSource();
        var ocupado = new Thread(() => { while (!parar.IsCancellationRequested) { } }) { IsBackground = true };
        ocupado.Start();
        try
        {
            var eu = Assert.Single(_processos.Listar(CancellationToken.None), p => p.Pid == Environment.ProcessId);

            // Uma thread cheia = 100 / núcleos (%). Metade disso já prova a medição.
            Assert.True(eu.CpuPercentual >= 50.0 / Environment.ProcessorCount, $"CPU medida: {eu.CpuPercentual}%");
        }
        finally
        {
            parar.Cancel();
        }
    }

    [Fact]
    public void Encerra_o_processo_quando_nome_e_inicio_conferem()
    {
        using var ping = AbrirPing();
        var visto = Assert.Single(_processos.Listar(CancellationToken.None), p => p.Pid == ping.Id);

        var resultado = _processos.Encerrar(visto.Pid, visto.Nome, visto.IniciadoEm);

        Assert.True(resultado.Sucesso, resultado.Mensagem);
        Assert.Contains("encerrado", resultado.Mensagem);
        Assert.True(ping.HasExited);
    }

    [Fact]
    public void Nao_encerra_se_o_pid_agora_e_outro_programa_ou_outra_execucao()
    {
        using var ping = AbrirPing();
        try
        {
            var outroNome = _processos.Encerrar(ping.Id, "notepad.exe", null);
            var outraHora = _processos.Encerrar(ping.Id, "PING.EXE", ping.StartTime.ToUniversalTime().AddMinutes(-5));

            Assert.False(outroNome.Sucesso);
            Assert.Contains("outro programa", outroNome.Mensagem);
            Assert.False(outraHora.Sucesso);
            Assert.Contains("reiniciado", outraHora.Mensagem);
            Assert.False(ping.HasExited);
        }
        finally
        {
            ping.Kill();
        }
    }

    [Fact]
    public void Processos_do_windows_e_o_proprio_agente_sao_protegidos()
    {
        var csrss = Process.GetProcessesByName("csrss")[0];

        Assert.Contains("essencial", _processos.Encerrar(csrss.Id, "csrss.exe", null).Mensagem);
        Assert.Contains("essencial", _processos.Encerrar(4, "System", null).Mensagem);
        Assert.Contains("agente", _processos.Encerrar(Environment.ProcessId, "testhost.exe", null).Mensagem);
        Assert.Contains("agente", _processos.Encerrar(99999, "jphelpdesk.agent.exe", null).Mensagem);
        Assert.Contains(Process.GetProcessesByName("csrss"), p => p.Id == csrss.Id);
    }

    [Fact]
    public void Pid_que_nao_existe_tem_mensagem_clara()
    {
        var resultado = _processos.Encerrar(int.MaxValue - 1, "fantasma.exe", null);

        Assert.False(resultado.Sucesso);
        Assert.Contains("não existe", resultado.Mensagem);
    }

    [Fact]
    public void Lista_de_servicos_traz_estado_e_inicializacao()
    {
        var lista = new ServicosWindows("JpHelpDeskAgent").Listar();

        var eventLog = Assert.Single(lista, s => s.Nome.Equals("EventLog", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(EstadosServico.EmExecucao, eventLog.Estado);
        Assert.Equal(InicializacoesServico.Automatica, eventLog.Inicializacao);
        Assert.False(string.IsNullOrWhiteSpace(eventLog.NomeExibicao));
        Assert.True(lista.Count > 50);
    }

    [Fact]
    public void Servico_do_agente_nao_para_nem_reinicia_e_servico_inexistente_e_explicado()
    {
        var servicos = new ServicosWindows("EventLog");

        Assert.Contains("agente", servicos.Alterar("eventlog", AcoesGerenciamento.PararServico).Mensagem);
        Assert.Contains("agente", servicos.Alterar("EventLog", AcoesGerenciamento.ReiniciarServico).Mensagem);
        Assert.Contains("já estava em execução", servicos.Alterar("EventLog", AcoesGerenciamento.IniciarServico).Mensagem);
        Assert.Contains("não existe", servicos.Alterar("JpServicoQueNaoExiste42", AcoesGerenciamento.IniciarServico).Mensagem);
    }
}
