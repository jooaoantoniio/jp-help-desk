using System.Diagnostics;
using HelpDesk.Agent.SessionHelper.Captura;

namespace HelpDesk.Agent.Tests.SessionHelper;

/// <summary>Captura de verdade: precisa de uma sessão com tela (não roda na sessão 0 nem em agente de CI sem desktop).</summary>
public class CapturaTelaTests
{
    private static CapturaTela Abrir()
    {
        Assert.SkipWhen(Process.GetCurrentProcess().SessionId == 0, "Sessão 0 não tem tela para capturar.");
        try
        {
            return new CapturaTela(0);
        }
        catch (CapturaIndisponivelException e)
        {
            Assert.Skip("Sem área de trabalho capturável nesta sessão: " + e.Message);
            throw;
        }
    }

    [Fact]
    public void Captura_o_monitor_principal_com_o_tamanho_informado()
    {
        using var captura = Abrir();
        var monitor = CapturaTela.Monitores()[0];

        var capturou = false;
        for (var i = 0; i < 20 && !capturou; i++)
        {
            capturou = captura.Capturar(250);
        }

        Assert.True(capturou, "Nenhuma imagem em 5 s (a primeira chamada deveria trazer a tela atual).");
        Assert.Equal(monitor.Largura, captura.Largura);
        Assert.Equal(monitor.Altura, captura.Altura);
        Assert.Equal(captura.Largura * 4 * captura.Altura, captura.Imagem.Length);
        Assert.Contains(captura.Imagem.ToArray(), b => b != 0);
    }

    [Fact]
    public void Lista_os_monitores_com_um_na_origem()
    {
        Assert.SkipWhen(Process.GetCurrentProcess().SessionId == 0, "Sessão 0 não tem tela.");
        var monitores = CapturaTela.Monitores();
        Assert.SkipWhen(monitores.Count == 0, "Nenhum monitor ligado à área de trabalho nesta sessão.");

        Assert.Single(monitores, m => m.Principal);
        Assert.All(monitores, m => Assert.True(m.Largura > 0 && m.Altura > 0));
        Assert.Equal(Enumerable.Range(0, monitores.Count), monitores.Select(m => m.Indice));
    }

    [Fact]
    public void Monitor_inexistente_e_recusado()
    {
        Assert.SkipWhen(Process.GetCurrentProcess().SessionId == 0, "Sessão 0 não tem tela.");

        Assert.Throws<CapturaIndisponivelException>(() => new CapturaTela(99));
    }
}
