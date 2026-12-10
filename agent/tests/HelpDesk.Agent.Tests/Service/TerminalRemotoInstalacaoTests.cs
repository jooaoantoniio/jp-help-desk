using HelpDesk.Agent.Core.Armazenamento;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Service.Instalacao;

namespace HelpDesk.Agent.Tests.Service;

/// <summary>Trava local do terminal remoto: instalador (TERMINAL_REMOTO) e comando "terminal-remoto" (ADR-014).</summary>
public sealed class TerminalRemotoInstalacaoTests : IDisposable
{
    private readonly string _pasta = Directory.CreateTempSubdirectory("jpagent-").FullName;
    private string Caminho => Path.Combine(_pasta, "agent.json");

    private ConfiguracaoAgente Ler() => new ArquivoConfiguracao(Caminho).Ler();

    private void Aplicar(string? servidor, string? token, bool? terminal) =>
        ConfiguracaoInstalador.Aplicar(new DadosInstalador(servidor, token, terminal), Caminho, permitirHttpLocal: false);

    [Fact]
    public void Instalacao_nova_sem_a_opcao_deixa_o_terminal_bloqueado()
    {
        Aplicar("https://helpdesk.empresa.com", "jpa_x", null);

        Assert.False(Ler().TerminalRemoto);
    }

    [Fact]
    public void Instalacao_com_a_opcao_libera_o_terminal()
    {
        Aplicar("https://helpdesk.empresa.com", "jpa_x", true);

        Assert.True(Ler().TerminalRemoto);
    }

    [Fact]
    public void Atualizacao_sem_a_opcao_mantem_o_que_estava()
    {
        Aplicar("https://helpdesk.empresa.com", "jpa_x", true);

        Aplicar("https://helpdesk.empresa.com", null, null);

        Assert.True(Ler().TerminalRemoto);
    }

    [Fact]
    public void Atualizacao_so_com_a_opcao_muda_apenas_o_terminal()
    {
        Aplicar("https://helpdesk.empresa.com", "jpa_x", true);

        Aplicar(null, null, false);

        Assert.Equal(new ConfiguracaoAgente("https://helpdesk.empresa.com", "jpa_x", false), Ler());
    }

    [Fact]
    public void Remover_o_token_apos_o_registro_preserva_a_trava()
    {
        Aplicar("https://helpdesk.empresa.com", "jpa_x", true);

        new ArquivoConfiguracao(Caminho).RemoverTokenRegistro();

        Assert.Equal(new ConfiguracaoAgente("https://helpdesk.empresa.com", null, true), Ler());
    }

    [Fact]
    public void Arquivo_antigo_sem_o_campo_le_como_bloqueado()
    {
        File.WriteAllText(Caminho, """{ "servidorUrl": "https://helpdesk.empresa.com" }""");

        Assert.False(Ler().TerminalRemoto);
    }

    [Theory]
    [InlineData("habilitar", true)]
    [InlineData("desabilitar", false)]
    public void Comando_terminal_remoto_liga_e_desliga(string acao, bool esperado)
    {
        Aplicar("https://helpdesk.empresa.com", null, !esperado);
        var saida = new StringWriter();

        var codigo = ComandoTerminalRemoto.Executar(["terminal-remoto", acao], Caminho, saida);

        Assert.Equal(0, codigo);
        Assert.Equal(esperado, Ler().TerminalRemoto);
        Assert.Contains(esperado ? "LIBERADO" : "BLOQUEADO", saida.ToString());
    }

    [Fact]
    public void Comando_terminal_remoto_sem_instalacao_falha_com_explicacao()
    {
        var saida = new StringWriter();

        Assert.Equal(1, ComandoTerminalRemoto.Executar(["terminal-remoto", "habilitar"], Caminho, saida));
        Assert.Contains("não configurado", saida.ToString());
        Assert.False(File.Exists(Caminho));
    }

    [Fact]
    public void Comando_terminal_remoto_sem_acao_mostra_o_uso()
    {
        var saida = new StringWriter();

        Assert.Equal(2, ComandoTerminalRemoto.Executar(["terminal-remoto"], Caminho, saida));
        Assert.Contains("habilitar|desabilitar|status", saida.ToString());
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("1", true)]
    [InlineData("0", false)]
    [InlineData(" SIM ", true)]
    public void Valor_de_TERMINAL_REMOTO_vindo_do_msi(string valor, bool? esperado)
    {
        Assert.Equal(new DadosInstalador("https://a.com", "jpa_x", esperado),
            ComandoConfigurar.Interpretar(["configurar", "--servidor", "https://a.com", "--token", "jpa_x", "--terminal-remoto", valor]));
    }

    [Fact]
    public void Valor_invalido_de_TERMINAL_REMOTO_e_recusado()
    {
        Assert.Throws<ConfiguracaoInvalidaException>(() =>
            ComandoConfigurar.Interpretar(["configurar", "--terminal-remoto", "talvez"]));
    }

    public void Dispose() => Directory.Delete(_pasta, recursive: true);
}
