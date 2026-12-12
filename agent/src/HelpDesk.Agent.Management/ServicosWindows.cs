using System.ComponentModel;
using System.ServiceProcess;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Sistema;

namespace HelpDesk.Agent.Management;

/// <summary>
/// Serviços do Windows pelo Service Control Manager (ADR-020). Iniciar, parar e reiniciar esperam o estado final por
/// até <see cref="LimitesGerenciamento.EsperaServicoSegundos"/> s cada. O serviço do próprio agente não pode ser parado
/// nem reiniciado pelo painel: o canal cairia sem resposta (e, parado, ninguém o religaria pelo painel).
/// </summary>
internal sealed class ServicosWindows(string servicoAgente)
{
    internal TimeSpan Espera { get; init; } = TimeSpan.FromSeconds(LimitesGerenciamento.EsperaServicoSegundos);

    public IReadOnlyList<ServicoAgente> Listar()
    {
        var servicos = ServiceController.GetServices();
        try
        {
            var lista = new List<ServicoAgente>(servicos.Length);
            foreach (var s in servicos.OrderBy(s => s.DisplayName, StringComparer.CurrentCultureIgnoreCase).Take(LimitesGerenciamento.MaximoServicos))
            {
                try
                {
                    lista.Add(new ServicoAgente(
                        Limitar(s.ServiceName), Limitar(s.DisplayName), Estado(s.Status), Inicializacao(s.StartType), s.CanStop));
                }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception)
                {
                    // Serviço removido durante a leitura: fica de fora.
                }
            }

            return lista;
        }
        finally
        {
            foreach (var s in servicos)
            {
                s.Dispose();
            }
        }
    }

    public ResultadoGerenciamento Alterar(string nome, string acao)
    {
        if (string.Equals(nome, servicoAgente, StringComparison.OrdinalIgnoreCase) && acao != AcoesGerenciamento.IniciarServico)
        {
            return new(false, "O serviço do agente do HelpDesk não pode ser parado nem reiniciado pelo painel: a conexão com este computador cairia.");
        }

        using var servico = new ServiceController(nome);
        string exibicao;
        try
        {
            exibicao = servico.DisplayName;
            _ = servico.Status;
        }
        catch (InvalidOperationException)
        {
            return new(false, $"O serviço \"{nome}\" não existe neste computador.");
        }

        try
        {
            return acao switch
            {
                AcoesGerenciamento.IniciarServico => Iniciar(servico, exibicao),
                AcoesGerenciamento.PararServico => Parar(servico, exibicao),
                AcoesGerenciamento.ReiniciarServico => Reiniciar(servico, exibicao),
                _ => new(false, $"Ação desconhecida: {acao}.")
            };
        }
        catch (System.ServiceProcess.TimeoutException)
        {
            servico.Refresh();
            return new(false, $"\"{exibicao}\" não terminou a mudança em {Espera.TotalSeconds:F0} s (estado atual: {Texto(servico.Status)}).",
                Estado(servico.Status));
        }
        catch (InvalidOperationException e)
        {
            servico.Refresh();
            var motivo = e.InnerException is Win32Exception w ? w.Message : e.Message;
            return new(false, $"O Windows recusou a ação em \"{exibicao}\": {motivo}", Estado(servico.Status));
        }
    }

    private ResultadoGerenciamento Iniciar(ServiceController servico, string exibicao)
    {
        if (servico.Status == ServiceControllerStatus.Running)
        {
            return new(true, $"\"{exibicao}\" já estava em execução.", EstadosServico.EmExecucao);
        }

        if (servico.StartType == ServiceStartMode.Disabled)
        {
            return new(false, $"\"{exibicao}\" está desabilitado. Mude o tipo de inicialização no computador antes de iniciá-lo.",
                Estado(servico.Status));
        }

        servico.Start();
        servico.WaitForStatus(ServiceControllerStatus.Running, Espera);
        return new(true, $"\"{exibicao}\" iniciado.", EstadosServico.EmExecucao);
    }

    private ResultadoGerenciamento Parar(ServiceController servico, string exibicao)
    {
        if (servico.Status == ServiceControllerStatus.Stopped)
        {
            return new(true, $"\"{exibicao}\" já estava parado.", EstadosServico.Parado);
        }

        if (!servico.CanStop)
        {
            return new(false, $"\"{exibicao}\" não aceita ser parado (o próprio Windows recusa).", Estado(servico.Status));
        }

        // Quem depende dele também para (o Windows exige); o técnico fica sabendo quais.
        var dependentes = servico.DependentServices
            .Where(d => d.Status != ServiceControllerStatus.Stopped)
            .Select(d => d.DisplayName)
            .ToList();

        servico.Stop(stopDependentServices: true);
        servico.WaitForStatus(ServiceControllerStatus.Stopped, Espera);
        return new(true, $"\"{exibicao}\" parado." + Dependentes(dependentes), EstadosServico.Parado);
    }

    private ResultadoGerenciamento Reiniciar(ServiceController servico, string exibicao)
    {
        if (servico.Status != ServiceControllerStatus.Stopped)
        {
            var parado = Parar(servico, exibicao);
            if (!parado.Sucesso)
            {
                return parado;
            }

            servico.Refresh();
        }

        var iniciado = Iniciar(servico, exibicao);
        return iniciado.Sucesso ? iniciado with { Mensagem = $"\"{exibicao}\" reiniciado." } : iniciado;
    }

    private static string Dependentes(List<string> nomes) =>
        nomes.Count == 0 ? string.Empty : " Também parados (dependem dele): " + string.Join(", ", nomes) + ".";

    internal static string Estado(ServiceControllerStatus status) => status switch
    {
        ServiceControllerStatus.Stopped => EstadosServico.Parado,
        ServiceControllerStatus.StartPending => EstadosServico.Iniciando,
        ServiceControllerStatus.StopPending => EstadosServico.Parando,
        ServiceControllerStatus.Running => EstadosServico.EmExecucao,
        ServiceControllerStatus.ContinuePending => EstadosServico.Continuando,
        ServiceControllerStatus.PausePending => EstadosServico.Pausando,
        _ => EstadosServico.Pausado
    };

    private static string Texto(ServiceControllerStatus status) => Estado(status).ToLowerInvariant().Replace('_', ' ');

    internal static string Inicializacao(ServiceStartMode modo) => modo switch
    {
        ServiceStartMode.Automatic => InicializacoesServico.Automatica,
        ServiceStartMode.Manual => InicializacoesServico.Manual,
        ServiceStartMode.Disabled => InicializacoesServico.Desabilitada,
        ServiceStartMode.Boot => InicializacoesServico.Boot,
        _ => InicializacoesServico.Sistema
    };

    private static string Limitar(string texto) =>
        texto.Length > LimitesGerenciamento.MaximoCaracteresNome ? texto[..LimitesGerenciamento.MaximoCaracteresNome] : texto;
}
