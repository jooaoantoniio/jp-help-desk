using HelpDesk.Agent.Core.Armazenamento;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Service.Instalacao;

namespace HelpDesk.Agent.Tests.Service;

/// <summary>Trava local da transferência de arquivos: instalador (TRANSFERENCIA_ARQUIVOS) e comando "transferencia-arquivos" (ADR-020).</summary>
public sealed class TransferenciaArquivosInstalacaoTests : IDisposable
{
    private readonly string _pasta = Directory.CreateTempSubdirectory("jpagent-").FullName;
    private string Caminho => Path.Combine(_pasta, "agent.json");

    private ConfiguracaoAgente Ler() => new ArquivoConfiguracao(Caminho).Ler();

    private void Aplicar(string? servidor, string? token, bool? transferencia, bool? terminal = null) =>
        ConfiguracaoInstalador.Aplicar(new DadosInstalador(servidor, token, terminal, TransferenciaArquivos: transferencia), Caminho, permitirHttpLocal: false);

    [Fact]
    public void Instalacao_nova_sem_a_opcao_deixa_bloqueado()
    {
        Aplicar("https://helpdesk.empresa.com", "jpa_x", null);

        Assert.False(Ler().TransferenciaArquivos);
    }

    [Fact]
    public void Instalacao_com_a_opcao_libera_so_a_transferencia()
    {
        Aplicar("https://helpdesk.empresa.com", "jpa_x", true);

        Assert.Equal(new ConfiguracaoAgente("https://helpdesk.empresa.com", "jpa_x", TransferenciaArquivos: true), Ler());
    }

    [Fact]
    public void Atualizacao_sem_a_opcao_mantem_e_so_com_a_opcao_muda_apenas_ela()
    {
        Aplicar("https://helpdesk.empresa.com", "jpa_x", true, terminal: true);

        Aplicar("https://helpdesk.empresa.com", null, null);
        Assert.True(Ler().TransferenciaArquivos);

        Aplicar(null, null, false);
        Assert.Equal(new ConfiguracaoAgente("https://helpdesk.empresa.com", "jpa_x", TerminalRemoto: true, TransferenciaArquivos: false), Ler());
    }

    [Fact]
    public void Arquivo_antigo_sem_o_campo_le_como_bloqueado()
    {
        File.WriteAllText(Caminho, """{ "servidorUrl": "https://helpdesk.empresa.com", "terminalRemoto": true }""");

        Assert.False(Ler().TransferenciaArquivos);
        Assert.False(new TravaTransferenciaArquivos(new ArquivoConfiguracao(Caminho)).Liberado());
    }

    [Fact]
    public void Trava_com_arquivo_ilegivel_fica_bloqueada()
    {
        File.WriteAllText(Caminho, "{ quebrado");

        Assert.False(new TravaTransferenciaArquivos(new ArquivoConfiguracao(Caminho)).Liberado());
    }

    [Theory]
    [InlineData("habilitar", true)]
    [InlineData("desabilitar", false)]
    public void Comando_liga_e_desliga(string acao, bool esperado)
    {
        Aplicar("https://helpdesk.empresa.com", null, !esperado);
        var saida = new StringWriter();

        var codigo = ComandoTransferenciaArquivos.Executar(["transferencia-arquivos", acao], Caminho, saida);

        Assert.Equal(0, codigo);
        Assert.Equal(esperado, Ler().TransferenciaArquivos);
        Assert.Equal(esperado, new TravaTransferenciaArquivos(new ArquivoConfiguracao(Caminho)).Liberado());
        Assert.Contains(esperado ? "LIBERADA" : "BLOQUEADA", saida.ToString());
    }

    [Fact]
    public void Comando_status_sem_instalacao_e_sem_acao()
    {
        var saida = new StringWriter();

        Assert.Equal(1, ComandoTransferenciaArquivos.Executar(["transferencia-arquivos", "habilitar"], Caminho, saida));
        Assert.Contains("não configurado", saida.ToString());
        Assert.Equal(2, ComandoTransferenciaArquivos.Executar(["transferencia-arquivos"], Caminho, saida));
        Assert.Contains("habilitar|desabilitar|status", saida.ToString());

        Aplicar("https://helpdesk.empresa.com", null, true);
        var status = new StringWriter();
        Assert.Equal(0, ComandoTransferenciaArquivos.Executar(["transferencia-arquivos", "status"], Caminho, status));
        Assert.Contains("liberada", status.ToString());
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("1", true)]
    [InlineData("0", false)]
    public void Valor_de_TRANSFERENCIA_ARQUIVOS_vindo_do_msi(string valor, bool? esperado)
    {
        Assert.Equal(new DadosInstalador("https://a.com", "jpa_x", TransferenciaArquivos: esperado),
            ComandoConfigurar.Interpretar(["configurar", "--servidor", "https://a.com", "--token", "jpa_x", "--transferencia-arquivos", valor]));
    }

    [Fact]
    public void Valor_invalido_de_TRANSFERENCIA_ARQUIVOS_e_recusado()
    {
        var erro = Assert.Throws<ConfiguracaoInvalidaException>(() =>
            ComandoConfigurar.Interpretar(["configurar", "--transferencia-arquivos", "talvez"]));
        Assert.Contains("TRANSFERENCIA_ARQUIVOS", erro.Message);
    }

    public void Dispose() => Directory.Delete(_pasta, recursive: true);
}
