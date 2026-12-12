using HelpDesk.Agent.Core.Armazenamento;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.RemoteAccess;
using HelpDesk.Agent.Service.Instalacao;
using Microsoft.Win32;

namespace HelpDesk.Agent.Tests.Service;

/// <summary>
/// Política de Ctrl+Alt+Del remoto (SoftwareSASGeneration), ligada só com a trava do não assistido (ADR-018, 4b).
/// Usa uma chave temporária do próprio usuário (HKCU): a política real da máquina nunca é tocada pelos testes.
/// </summary>
public sealed class PoliticaCtrlAltDelTests : IDisposable
{
    private readonly string _caminho = $@"Software\JpHelpDeskTestes\{Guid.NewGuid():N}";
    private readonly string _pasta = Directory.CreateTempSubdirectory("jpagent-").FullName;
    private PoliticaCtrlAltDel Politica => new(Registry.CurrentUser, _caminho);

    private void Definir(int? valor)
    {
        using var chave = Registry.CurrentUser.CreateSubKey(_caminho);
        if (valor is { } v)
        {
            chave.SetValue(PoliticaCtrlAltDel.NomeValor, v, RegistryValueKind.DWord);
        }
    }

    private object? Ler()
    {
        using var chave = Registry.CurrentUser.OpenSubKey(_caminho);
        return chave?.GetValue(PoliticaCtrlAltDel.NomeValor);
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData(0, 1)]
    [InlineData(2, 3)] // acessibilidade continua
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    public void Ligar_acrescenta_servicos_ao_que_ja_havia(int? antes, int depois)
    {
        Definir(antes);

        Politica.Aplicar(true);

        Assert.Equal(depois, Ler());
        Assert.True(Politica.PermiteServicos());
    }

    [Theory]
    [InlineData(1, null)]
    [InlineData(3, 2)] // acessibilidade continua
    [InlineData(2, 2)]
    [InlineData(null, null)]
    public void Desligar_tira_so_servicos(int? antes, int? depois)
    {
        Definir(antes);

        Politica.Aplicar(false);

        Assert.Equal(depois, Ler());
        Assert.False(Politica.PermiteServicos());
    }

    [Fact]
    public void Comando_habilitar_e_desabilitar_mexe_na_politica_junto_com_a_trava()
    {
        var config = Path.Combine(_pasta, "agent.json");
        ConfiguracaoInstalador.Aplicar(new DadosInstalador("https://helpdesk.empresa.com", "jpa_x"), config, permitirHttpLocal: false);
        var saida = new StringWriter();

        Assert.Equal(0, ComandoAcessoNaoAssistido.Executar(["acesso-nao-assistido", "habilitar"], config, saida, Politica));
        Assert.Equal(1, Ler());
        Assert.Contains("política do Windows ligada", saida.ToString());

        Assert.Equal(0, ComandoAcessoNaoAssistido.Executar(["acesso-nao-assistido", "status"], config, saida, Politica));
        Assert.Contains("Ctrl+Alt+Del remoto: permitido", saida.ToString());

        Assert.Equal(0, ComandoAcessoNaoAssistido.Executar(["acesso-nao-assistido", "desabilitar"], config, saida, Politica));
        Assert.Null(Ler());
        Assert.False(new ArquivoConfiguracao(config).Ler().AcessoNaoAssistido);
    }

    [Fact]
    public void Comando_sem_politica_em_desenvolvimento_so_mexe_na_trava()
    {
        var config = Path.Combine(_pasta, "agent.json");
        ConfiguracaoInstalador.Aplicar(new DadosInstalador("https://helpdesk.empresa.com", "jpa_x"), config, permitirHttpLocal: false);

        Assert.Equal(0, ComandoAcessoNaoAssistido.Executar(["acesso-nao-assistido", "habilitar"], config, new StringWriter()));

        Assert.True(new ArquivoConfiguracao(config).Ler().AcessoNaoAssistido);
        Assert.Null(Ler());
    }

    [Theory]
    [InlineData(true, null)]  // a instalação tinha ligado: desliga
    [InlineData(false, 1)]    // trava bloqueada: a política pode ser de outra pessoa, não mexe
    public void Desinstalar_desliga_a_politica_so_se_a_trava_estava_liberada(bool trava, int? depois)
    {
        var config = Path.Combine(_pasta, "agent.json");
        ConfiguracaoInstalador.Aplicar(new DadosInstalador("https://helpdesk.empresa.com", "jpa_x", AcessoNaoAssistido: trava), config, permitirHttpLocal: false);
        Definir(1);

        PoliticaAcessoNaoAssistido.AoDesinstalar(config, Politica, new StringWriter());

        Assert.Equal(depois, Ler());
    }

    [Fact]
    public void Desinstalar_sem_configuracao_nao_mexe()
    {
        Definir(1);

        PoliticaAcessoNaoAssistido.AoDesinstalar(Path.Combine(_pasta, "nao-existe.json"), Politica, new StringWriter());

        Assert.Equal(1, Ler());
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_caminho, throwOnMissingSubKey: false);
        Directory.Delete(_pasta, recursive: true);
    }
}
