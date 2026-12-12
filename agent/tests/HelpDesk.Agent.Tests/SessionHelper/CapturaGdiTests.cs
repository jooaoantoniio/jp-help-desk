using System.Diagnostics;
using HelpDesk.Agent.SessionHelper.Captura;

namespace HelpDesk.Agent.Tests.SessionHelper;

/// <summary>
/// Captura GDI de verdade (alternativa para sessões RDP sem DXGI, 4c). Roda também no console: lá o resultado tem
/// de bater com o DXGI.
/// </summary>
public class CapturaGdiTests
{
    private static void ExigirTela()
    {
        Assert.SkipWhen(Process.GetCurrentProcess().SessionId == 0, "Sessão 0 não tem tela para capturar.");
        Assert.SkipWhen(CapturaGdi.Monitores().Count == 0, "Nenhum monitor nesta sessão.");
    }

    [Fact]
    public void Lista_os_mesmos_monitores_que_o_DXGI_com_um_principal_na_origem()
    {
        ExigirTela();
        var gdi = CapturaGdi.Monitores();

        var principal = Assert.Single(gdi, m => m.Principal);
        Assert.Equal((0, 0), (principal.X, principal.Y));
        Assert.Equal(Enumerable.Range(0, gdi.Count), gdi.Select(m => m.Indice));

        var dxgi = CapturaTela.Monitores();
        Assert.SkipWhen(dxgi.Count == 0, "DXGI sem monitores nesta sessão (ex.: RDP): nada a comparar.");
        Assert.Equal(
            dxgi.Select(m => (m.X, m.Y, m.Largura, m.Altura)).Order(),
            gdi.Select(m => (m.X, m.Y, m.Largura, m.Altura)).Order());
    }

    [Fact]
    public void Captura_o_monitor_principal_inteiro_com_conteudo()
    {
        ExigirTela();
        var monitor = CapturaGdi.Monitores().Single(m => m.Principal);
        using var captura = new CapturaGdi(monitor);

        Assert.True(captura.Capturar(0), "A primeira captura sempre traz a tela atual.");
        Assert.Equal(monitor.Largura, captura.Largura);
        Assert.Equal(monitor.Altura, captura.Altura);
        Assert.Equal(captura.Passo * captura.Altura, captura.Imagem.Length);
        Assert.Contains(captura.Imagem.ToArray(), b => b != 0);
    }

    [Fact]
    public void No_console_a_captura_continua_sendo_a_do_DXGI()
    {
        ExigirTela();
        Assert.SkipWhen(CapturaGdi.SessaoRemota(), "Esta é uma sessão de Área de Trabalho Remota.");
        Assert.SkipWhen(CapturaTela.Monitores().Count == 0, "DXGI indisponível nesta máquina.");

        using var captura = CapturaTela.Abrir(0);

        Assert.IsType<CapturaTela>(captura);
        Assert.Equal(CapturaTela.Monitores().Count, CapturaTela.MonitoresDaSessao().Count);
    }
}
