using HelpDesk.Agent.Inventory;

namespace HelpDesk.Agent.Tests.Inventory;

/// <summary>Leituras reais do Windows usadas no monitoramento contínuo.</summary>
public class MedidorRecursosWindowsTests
{
    private readonly MedidorRecursosWindows _medidor = new();

    [Fact]
    public void Tempos_de_cpu_avancam_e_o_kernel_inclui_o_ocioso()
    {
        var antes = _medidor.LerTemposCpu();
        var fim = DateTime.UtcNow.AddMilliseconds(200);
        while (DateTime.UtcNow < fim)
        {
            // gira um pouco para os contadores andarem
        }

        var depois = _medidor.LerTemposCpu();

        Assert.True(depois.Kernel + depois.Usuario > antes.Kernel + antes.Usuario);
        Assert.True(depois.Kernel >= depois.Ocioso);
    }

    [Fact]
    public void Memoria_fisica_tem_total_e_disponivel_coerentes()
    {
        var memoria = _medidor.LerMemoria();

        Assert.True(memoria.TotalBytes > 512L * 1024 * 1024);
        Assert.InRange(memoria.DisponivelBytes, 1, memoria.TotalBytes);
    }

    [Fact]
    public void Volumes_incluem_o_disco_do_sistema()
    {
        var sistema = Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');

        var volume = Assert.Single(_medidor.LerVolumes(), v => string.Equals(v.Unidade, sistema, StringComparison.OrdinalIgnoreCase));

        Assert.True(volume.TotalBytes > 0);
        Assert.InRange(volume.LivreBytes, 0, volume.TotalBytes);
    }
}
