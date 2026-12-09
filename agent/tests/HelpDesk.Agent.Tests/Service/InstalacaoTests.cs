using HelpDesk.Agent.Core.Armazenamento;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Service.Instalacao;

namespace HelpDesk.Agent.Tests.Service;

public sealed class ConfiguracaoInstaladorTests : IDisposable
{
    private readonly string _pasta = Directory.CreateTempSubdirectory("jpagent-").FullName;
    private string Caminho => Path.Combine(_pasta, "agent.json");

    private void Aplicar(string? servidor, string? token) =>
        ConfiguracaoInstalador.Aplicar(new DadosInstalador(servidor, token), Caminho, permitirHttpLocal: false);

    [Fact]
    public void Primeira_instalacao_grava_agent_json()
    {
        Aplicar(" https://helpdesk.empresa.com ", "jpa_token123");

        Assert.Equal(new ConfiguracaoAgente("https://helpdesk.empresa.com", "jpa_token123"), new ArquivoConfiguracao(Caminho).Ler());
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("  ", "")]
    public void Sem_dados_e_recusado(string? servidor, string? token)
    {
        Assert.Throws<ConfiguracaoInvalidaException>(() => Aplicar(servidor, token));
        Assert.False(File.Exists(Caminho));
    }

    [Theory]
    [InlineData("http://helpdesk.empresa.com")]   // canal sem TLS
    [InlineData("helpdesk.empresa.com")]
    public void Endereco_inseguro_ou_invalido_falha_a_instalacao(string servidor)
    {
        Assert.Throws<ConfiguracaoInvalidaException>(() => Aplicar(servidor, "jpa_token"));
        Assert.False(File.Exists(Caminho));
    }

    [Fact]
    public void Atualizacao_so_com_servidor_mantem_o_token_pendente()
    {
        File.WriteAllText(Caminho, """{ "servidorUrl": "https://antigo.com", "tokenRegistro": "jpa_pendente" }""");

        Aplicar("https://novo.com", null);

        Assert.Equal(new ConfiguracaoAgente("https://novo.com", "jpa_pendente"), new ArquivoConfiguracao(Caminho).Ler());
    }

    [Fact]
    public void Token_novo_mantem_o_servidor_atual()
    {
        File.WriteAllText(Caminho, """{ "servidorUrl": "https://a.com", "tokenRegistro": null }""");

        Aplicar(null, "jpa_novo");

        Assert.Equal(new ConfiguracaoAgente("https://a.com", "jpa_novo"), new ArquivoConfiguracao(Caminho).Ler());
    }

    [Fact]
    public void Token_sem_servidor_e_sem_arquivo_e_recusado()
    {
        Assert.Throws<ConfiguracaoInvalidaException>(() => Aplicar(null, "jpa_token"));
        Assert.False(File.Exists(Caminho));
    }

    [Fact]
    public void Arquivo_corrompido_e_substituido()
    {
        File.WriteAllText(Caminho, "{ corrompido");

        Aplicar("https://a.com", "jpa_x");

        Assert.Equal(new ConfiguracaoAgente("https://a.com", "jpa_x"), new ArquivoConfiguracao(Caminho).Ler());
    }

    public void Dispose() => Directory.Delete(_pasta, recursive: true);
}

public class ComandoConfigurarTests
{
    [Fact]
    public void Le_servidor_e_token_em_qualquer_ordem()
    {
        Assert.Equal(new DadosInstalador("https://a.com", "jpa_x"),
            ComandoConfigurar.Interpretar(["configurar", "--token", "jpa_x", "--servidor", "https://a.com"]));
    }

    [Fact]
    public void Valores_vazios_do_msi_viram_strings_vazias()
    {
        // O MSI passa --token "" quando a propriedade não foi informada; ConfiguracaoInstalador trata como ausente.
        Assert.Equal(new DadosInstalador("https://a.com", ""),
            ComandoConfigurar.Interpretar(["configurar", "--servidor", "https://a.com", "--token", ""]));
    }

    [Fact]
    public void Argumento_fora_de_posicao_nao_ecoa_o_valor()
    {
        var erro = Assert.Throws<ConfiguracaoInvalidaException>(() =>
            ComandoConfigurar.Interpretar(["configurar", "jpa_segredo", "--servidor"]));

        Assert.DoesNotContain("jpa_segredo", erro.Message);
    }

    [Theory]
    [InlineData("https://helpdesk.empresa.com", 0, "aceito: https://helpdesk.empresa.com/")]
    [InlineData("", 0, "mantém o atual")]
    [InlineData("http://helpdesk.empresa.com", 1, "Instalação recusada: ServidorUrl deve usar https://")]
    public void Validar_explica_o_resultado_no_log_do_msi(string servidor, int codigoEsperado, string trecho)
    {
        var saida = new StringWriter();

        var codigo = ComandoConfigurar.Validar(["validar", "--servidor", servidor], permitirHttpLocal: false, saida);

        Assert.Equal(codigoEsperado, codigo);
        Assert.Contains(trecho, saida.ToString());
    }

    [Fact]
    public void Opcao_sem_valor_e_recusada()
    {
        Assert.Throws<ConfiguracaoInvalidaException>(() => ComandoConfigurar.Interpretar(["configurar", "--servidor"]));
    }
}

public class RemocaoAgenteTests
{
    [Fact]
    public void Remove_a_chave_e_a_pasta_de_dados()
    {
        var pasta = Directory.CreateTempSubdirectory("jpagent-").FullName;
        Directory.CreateDirectory(Path.Combine(pasta, "logs"));
        File.WriteAllText(Path.Combine(pasta, "estado.json"), "{}");
        var chave = new ProvedorChaveDeTeste();
        chave.ObterOuCriar().Dispose();

        var codigo = RemocaoAgente.Executar(chave, pasta, TextWriter.Null);

        Assert.Equal(0, codigo);
        Assert.False(chave.Existe());
        Assert.False(Directory.Exists(pasta));
    }

    [Fact]
    public void Pasta_ja_removida_nao_e_erro()
    {
        var codigo = RemocaoAgente.Executar(new ProvedorChaveDeTeste(), Path.Combine(Path.GetTempPath(), $"jpagent-inexistente-{Guid.NewGuid():N}"), TextWriter.Null);

        Assert.Equal(0, codigo);
    }
}
