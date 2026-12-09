using HelpDesk.Agent.Core.Sistema;

namespace HelpDesk.Agent.Tests.Core;

public class InformacoesWindowsTests
{
    [Fact]
    public void Coleta_os_dados_do_windows_atual()
    {
        var dados = new InformacoesWindows("1.2.3").Obter();

        Assert.False(string.IsNullOrWhiteSpace(dados.Hostname));
        Assert.StartsWith("Microsoft Windows", dados.SistemaOperacional);
        Assert.Matches(@"^10\.0\.\d+\.\d+", dados.VersaoSistema);
        Assert.Contains(dados.TipoInstalacao, new[] { "Client", "Server", "Server Core" });
        Assert.Equal("1.2.3", dados.VersaoAgente);
        Assert.False(string.IsNullOrWhiteSpace(dados.Arquitetura));
        // Limites aceitos pelo backend.
        Assert.True(dados.VersaoSistema.Length <= 50 && dados.SistemaOperacional.Length <= 200);
    }

    [Theory]
    [InlineData("Windows 10 Pro", 26100, "Client", "Microsoft Windows 11 Pro")]       // particularidade do registro no Win 11
    [InlineData("Windows 10 Enterprise", 19045, "Client", "Microsoft Windows 10 Enterprise")]
    [InlineData("Windows Server 2022 Datacenter", 20348, "Server Core", "Microsoft Windows Server 2022 Datacenter")]
    [InlineData("Windows Server 2016 Standard", 14393, "Server", "Microsoft Windows Server 2016 Standard")]
    [InlineData(null, 0, "Client", "Microsoft Windows")]
    public void Nome_do_produto_e_corrigido_e_normalizado(string? productName, int build, string tipo, string esperado)
    {
        Assert.Equal(esperado, InformacoesWindows.NomeProduto(productName, build, tipo));
    }
}
