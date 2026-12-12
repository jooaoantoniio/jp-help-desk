using HelpDesk.Agent.Core.Armazenamento;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Service.Instalacao;

namespace HelpDesk.Agent.Tests.Service;

/// <summary>Trava local do acesso não assistido: instalador (ACESSO_NAO_ASSISTIDO) e comando "acesso-nao-assistido" (ADR-018).</summary>
public sealed class AcessoNaoAssistidoInstalacaoTests : IDisposable
{
    private readonly string _pasta = Directory.CreateTempSubdirectory("jpagent-").FullName;
    private string Caminho => Path.Combine(_pasta, "agent.json");

    private ConfiguracaoAgente Ler() => new ArquivoConfiguracao(Caminho).Ler();

    private void Aplicar(string? servidor, string? token, bool? terminal = null, bool? naoAssistido = null) =>
        ConfiguracaoInstalador.Aplicar(new DadosInstalador(servidor, token, terminal, naoAssistido), Caminho, permitirHttpLocal: false);

    [Fact]
    public void Instalacao_nova_sem_a_opcao_deixa_bloqueado()
    {
        Aplicar("https://helpdesk.empresa.com", "jpa_x");

        Assert.False(Ler().AcessoNaoAssistido);
        Assert.False(new TravaAcessoNaoAssistido(new ArquivoConfiguracao(Caminho)).Liberado());
    }

    [Fact]
    public void Instalacao_com_a_opcao_libera_sem_mexer_no_terminal()
    {
        Aplicar("https://helpdesk.empresa.com", "jpa_x", naoAssistido: true);

        Assert.Equal(new ConfiguracaoAgente("https://helpdesk.empresa.com", "jpa_x", TerminalRemoto: false, AcessoNaoAssistido: true), Ler());
        Assert.True(new TravaAcessoNaoAssistido(new ArquivoConfiguracao(Caminho)).Liberado());
    }

    [Fact]
    public void Atualizacao_sem_a_opcao_mantem_e_so_com_a_opcao_muda_apenas_a_trava()
    {
        Aplicar("https://helpdesk.empresa.com", "jpa_x", terminal: true, naoAssistido: true);

        Aplicar("https://helpdesk.empresa.com", null);
        Assert.True(Ler().AcessoNaoAssistido);

        Aplicar(null, null, naoAssistido: false);
        Assert.Equal(new ConfiguracaoAgente("https://helpdesk.empresa.com", "jpa_x", TerminalRemoto: true, AcessoNaoAssistido: false), Ler());
    }

    [Fact]
    public void Arquivo_antigo_sem_o_campo_ou_ilegivel_le_como_bloqueado()
    {
        File.WriteAllText(Caminho, """{ "servidorUrl": "https://helpdesk.empresa.com", "terminalRemoto": true }""");
        Assert.False(Ler().AcessoNaoAssistido);

        File.WriteAllText(Caminho, "{ quebrado");
        Assert.False(new TravaAcessoNaoAssistido(new ArquivoConfiguracao(Caminho)).Liberado());
    }

    [Theory]
    [InlineData("habilitar", true, "LIBERADO")]
    [InlineData("desabilitar", false, "BLOQUEADO")]
    public void Comando_liga_e_desliga(string acao, bool esperado, string texto)
    {
        Aplicar("https://helpdesk.empresa.com", null, naoAssistido: !esperado);
        var saida = new StringWriter();

        Assert.Equal(0, ComandoAcessoNaoAssistido.Executar(["acesso-nao-assistido", acao], Caminho, saida));
        Assert.Equal(esperado, Ler().AcessoNaoAssistido);
        Assert.Contains(texto, saida.ToString());

        saida = new StringWriter();
        Assert.Equal(0, ComandoAcessoNaoAssistido.Executar(["acesso-nao-assistido", "status"], Caminho, saida));
        Assert.Contains(esperado ? "liberado" : "bloqueado", saida.ToString());
    }

    [Fact]
    public void Comando_sem_instalacao_falha_e_sem_acao_mostra_o_uso()
    {
        var saida = new StringWriter();
        Assert.Equal(1, ComandoAcessoNaoAssistido.Executar(["acesso-nao-assistido", "habilitar"], Caminho, saida));
        Assert.Contains("não configurado", saida.ToString());
        Assert.False(File.Exists(Caminho));

        Assert.Equal(2, ComandoAcessoNaoAssistido.Executar(["acesso-nao-assistido"], Caminho, saida));
        Assert.Contains("habilitar|desabilitar|status", saida.ToString());
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("1", true)]
    [InlineData("0", false)]
    public void Valor_de_ACESSO_NAO_ASSISTIDO_vindo_do_msi(string valor, bool? esperado)
    {
        Assert.Equal(new DadosInstalador("https://a.com", "jpa_x", true, esperado),
            ComandoConfigurar.Interpretar(["configurar", "--servidor", "https://a.com", "--token", "jpa_x", "--terminal-remoto", "1",
                "--acesso-nao-assistido", valor]));
    }

    [Fact]
    public void Valor_invalido_de_ACESSO_NAO_ASSISTIDO_e_recusado_com_o_nome_da_propriedade()
    {
        var erro = Assert.Throws<ConfiguracaoInvalidaException>(() =>
            ComandoConfigurar.Interpretar(["configurar", "--acesso-nao-assistido", "talvez"]));
        Assert.Contains("ACESSO_NAO_ASSISTIDO", erro.Message);
    }

    public void Dispose() => Directory.Delete(_pasta, recursive: true);
}
