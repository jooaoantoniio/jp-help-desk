using HelpDesk.Agent.Core.Armazenamento;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Service.Instalacao;

namespace HelpDesk.Agent.Tests.Service;

/// <summary>Trava local de processos e serviços: instalador (GERENCIAMENTO_REMOTO) e comando "gerenciamento-remoto" (ADR-020).</summary>
public sealed class GerenciamentoRemotoInstalacaoTests : IDisposable
{
    private readonly string _pasta = Directory.CreateTempSubdirectory("jpagent-").FullName;
    private string Caminho => Path.Combine(_pasta, "agent.json");

    private ConfiguracaoAgente Ler() => new ArquivoConfiguracao(Caminho).Ler();

    private void Aplicar(string? servidor, string? token, bool? gerenciamento, bool? terminal = null) =>
        ConfiguracaoInstalador.Aplicar(new DadosInstalador(servidor, token, terminal, GerenciamentoRemoto: gerenciamento), Caminho, permitirHttpLocal: false);

    [Fact]
    public void Instalacao_nova_sem_a_opcao_deixa_bloqueado()
    {
        Aplicar("https://helpdesk.empresa.com", "jpa_x", null);

        Assert.False(Ler().GerenciamentoRemoto);
    }

    [Fact]
    public void Instalacao_com_a_opcao_libera_so_o_gerenciamento()
    {
        Aplicar("https://helpdesk.empresa.com", "jpa_x", true);

        Assert.Equal(new ConfiguracaoAgente("https://helpdesk.empresa.com", "jpa_x", GerenciamentoRemoto: true), Ler());
    }

    [Fact]
    public void Atualizacao_sem_a_opcao_mantem_e_so_com_a_opcao_muda_apenas_ela()
    {
        Aplicar("https://helpdesk.empresa.com", "jpa_x", true, terminal: true);

        Aplicar("https://helpdesk.empresa.com", null, null);
        Assert.True(Ler().GerenciamentoRemoto);

        Aplicar(null, null, false);
        Assert.Equal(new ConfiguracaoAgente("https://helpdesk.empresa.com", "jpa_x", TerminalRemoto: true, GerenciamentoRemoto: false), Ler());
    }

    [Fact]
    public void Arquivo_antigo_sem_o_campo_le_como_bloqueado()
    {
        File.WriteAllText(Caminho, """{ "servidorUrl": "https://helpdesk.empresa.com", "terminalRemoto": true }""");

        Assert.False(Ler().GerenciamentoRemoto);
        Assert.False(new TravaGerenciamentoRemoto(new ArquivoConfiguracao(Caminho)).Liberado());
    }

    [Fact]
    public void Trava_com_arquivo_ilegivel_fica_bloqueada()
    {
        File.WriteAllText(Caminho, "{ quebrado");

        Assert.False(new TravaGerenciamentoRemoto(new ArquivoConfiguracao(Caminho)).Liberado());
    }

    [Theory]
    [InlineData("habilitar", true)]
    [InlineData("desabilitar", false)]
    public void Comando_liga_e_desliga(string acao, bool esperado)
    {
        Aplicar("https://helpdesk.empresa.com", null, !esperado);
        var saida = new StringWriter();

        var codigo = ComandoGerenciamentoRemoto.Executar(["gerenciamento-remoto", acao], Caminho, saida);

        Assert.Equal(0, codigo);
        Assert.Equal(esperado, Ler().GerenciamentoRemoto);
        Assert.Equal(esperado, new TravaGerenciamentoRemoto(new ArquivoConfiguracao(Caminho)).Liberado());
        Assert.Contains(esperado ? "LIBERADO" : "BLOQUEADO", saida.ToString());
    }

    [Fact]
    public void Comando_status_sem_instalacao_e_sem_acao()
    {
        var saida = new StringWriter();

        Assert.Equal(1, ComandoGerenciamentoRemoto.Executar(["gerenciamento-remoto", "habilitar"], Caminho, saida));
        Assert.Contains("não configurado", saida.ToString());
        Assert.Equal(2, ComandoGerenciamentoRemoto.Executar(["gerenciamento-remoto"], Caminho, saida));
        Assert.Contains("habilitar|desabilitar|status", saida.ToString());

        Aplicar("https://helpdesk.empresa.com", null, true);
        var status = new StringWriter();
        Assert.Equal(0, ComandoGerenciamentoRemoto.Executar(["gerenciamento-remoto", "status"], Caminho, status));
        Assert.Contains("liberado", status.ToString());
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("1", true)]
    [InlineData("0", false)]
    public void Valor_de_GERENCIAMENTO_REMOTO_vindo_do_msi(string valor, bool? esperado)
    {
        Assert.Equal(new DadosInstalador("https://a.com", "jpa_x", GerenciamentoRemoto: esperado),
            ComandoConfigurar.Interpretar(["configurar", "--servidor", "https://a.com", "--token", "jpa_x", "--gerenciamento-remoto", valor]));
    }

    [Fact]
    public void Valor_invalido_de_GERENCIAMENTO_REMOTO_e_recusado()
    {
        var erro = Assert.Throws<ConfiguracaoInvalidaException>(() =>
            ComandoConfigurar.Interpretar(["configurar", "--gerenciamento-remoto", "talvez"]));
        Assert.Contains("GERENCIAMENTO_REMOTO", erro.Message);
    }

    public void Dispose() => Directory.Delete(_pasta, recursive: true);
}
