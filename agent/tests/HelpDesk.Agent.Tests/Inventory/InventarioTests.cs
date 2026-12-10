using System.Net;
using System.Net.NetworkInformation;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Sistema;
using HelpDesk.Agent.Inventory;
using Microsoft.Extensions.Logging.Abstractions;

namespace HelpDesk.Agent.Tests.Inventory;

/// <summary>Regras de limpeza e filtro do inventário (sem depender do WMI ou do registro desta máquina).</summary>
public class InventarioTests
{
    // ---------- Firmware ----------

    [Theory]
    [InlineData("To be filled by O.E.M.")]
    [InlineData("Default string")]
    [InlineData("System Serial Number")]
    [InlineData("  0 ")]
    [InlineData("")]
    [InlineData(null)]
    public void Valor_generico_de_firmware_vira_nao_informado(string? valor) =>
        Assert.Null(Normalizacao.TextoFirmware(valor, 100));

    [Fact]
    public void Texto_real_e_limpo_e_cortado()
    {
        Assert.Equal("Dell Inc.", Normalizacao.TextoFirmware("  Dell Inc.\0 ", 100));
        Assert.Equal("Intel(R) Core(TM) i5-8250U CPU @ 1.60GHz", Normalizacao.Texto("Intel(R) Core(TM) i5-8250U   CPU @ 1.60GHz", 100));
        Assert.Equal("abc", Normalizacao.Texto("abcdef", 3));
    }

    [Theory]
    [InlineData(4, "SSD")]
    [InlineData(3, "HDD")]
    [InlineData(0, null)]
    public void Tipo_de_midia(int codigo, string? esperado) => Assert.Equal(esperado, Normalizacao.TipoMidia((ushort)codigo));

    [Fact]
    public void Barramento_e_mac()
    {
        Assert.Equal("NVMe", Normalizacao.Barramento((ushort)17));
        Assert.Null(Normalizacao.Barramento((ushort)0));
        Assert.Equal("00-15-5D-01-02-0A", Normalizacao.Mac([0x00, 0x15, 0x5D, 0x01, 0x02, 0x0A]));
        Assert.Null(Normalizacao.Mac([0, 0, 0, 0, 0, 0]));
        Assert.Null(Normalizacao.Mac([]));
    }

    // ---------- Programas instalados ----------

    [Fact]
    public void Programa_comum_entra_com_data_convertida()
    {
        var s = Softwares.Converter(Entrada("7-Zip 24.08 (x64)", versao: "24.08", fabricante: "Igor Pavlov", data: "20240811"),
            Softwares.EscopoMaquina, "64 bits");

        Assert.NotNull(s);
        Assert.Equal("7-Zip 24.08 (x64)", s.Nome);
        Assert.Equal(new DateOnly(2024, 8, 11), s.InstaladoEm);
        Assert.Equal("64 bits", s.Arquitetura);
    }

    [Theory]
    [InlineData(null, null, null, null)] // sem nome
    [InlineData("Componente", 1, null, null)] // SystemComponent = 1
    [InlineData("Filho", null, "{PAI}", null)] // entrada filha de outro produto
    [InlineData("Atualização", null, null, "Security Update")]
    [InlineData("Atualização de Segurança para Microsoft Office (KB5002700)", null, null, null)]
    public void Programa_que_o_Windows_esconde_fica_de_fora(string? nome, int? componente, string? pai, string? tipo) =>
        Assert.Null(Softwares.Converter(new EntradaDesinstalacao(nome, "1.0", null, null, componente, pai, tipo), Softwares.EscopoMaquina, "64 bits"));

    [Fact]
    public void Data_invalida_nao_impede_o_programa()
    {
        var s = Softwares.Converter(Entrada("App", data: "11/08/2024"), Softwares.EscopoMaquina, "32 bits");
        Assert.NotNull(s);
        Assert.Null(s.InstaladoEm);
    }

    [Fact]
    public void Consolidar_remove_duplicata_e_ordena()
    {
        var lista = Softwares.Consolidar(
        [
            new SoftwareInventario("zeta", "1", null, null, Softwares.EscopoMaquina, "64 bits"),
            new SoftwareInventario("Alfa", "2", null, null, Softwares.EscopoMaquina, "64 bits"),
            new SoftwareInventario("ALFA", "2", null, null, Softwares.EscopoMaquina, "64 bits"),
            new SoftwareInventario("Alfa", "2", null, null, Softwares.EscopoMaquina, "32 bits")
        ]);

        Assert.Equal(["Alfa", "Alfa", "zeta"], lista.Select(s => s.Nome));
    }

    [Theory]
    [InlineData("S-1-5-21-111-222-333-1001", true)]
    [InlineData("S-1-5-21-111-222-333-1001_Classes", false)]
    [InlineData("S-1-5-18", false)] // SYSTEM
    [InlineData(".DEFAULT", false)]
    public void So_perfis_de_pessoas_entram(string sid, bool esperado) => Assert.Equal(esperado, Softwares.EhPerfilDeUsuario(sid));

    // ---------- Rede ----------

    [Fact]
    public void Placa_ligada_com_ip_entra_sem_link_local_e_apipa()
    {
        var r = Redes.Converter(Placa(OperationalStatus.Up, NetworkInterfaceType.Ethernet,
            "192.168.0.10", "169.254.1.2", "fe80::1", "2804:14c::10"));

        Assert.NotNull(r);
        Assert.Equal(["192.168.0.10"], r.Ipv4);
        Assert.Equal(["2804:14c::10"], r.Ipv6);
        Assert.Equal(["192.168.0.1"], r.Gateways);
        Assert.Equal("AA-BB-CC-DD-EE-FF", r.Mac);
        Assert.Equal(1000, r.VelocidadeMbps);
    }

    [Fact]
    public void Gateway_ipv6_de_link_local_fica_mas_sem_o_indice_da_placa()
    {
        var placa = Placa(OperationalStatus.Up, NetworkInterfaceType.Wireless80211, "192.168.15.100") with
        {
            Gateways = [IPAddress.Parse("fe80::dac6:78ff:fe60:5720%16"), IPAddress.Parse("192.168.15.1")]
        };

        Assert.Equal(["fe80::dac6:78ff:fe60:5720", "192.168.15.1"], Redes.Converter(placa)!.Gateways);
    }

    [Fact]
    public void Placa_virtual_com_ip_real_entra()
    {
        // Host Hyper-V: o IP da máquina fica no "vEthernet", que é virtual — não pode sumir do inventário.
        var placa = Placa(OperationalStatus.Up, NetworkInterfaceType.Ethernet, "10.0.0.5") with
        {
            Nome = "vEthernet (Externa)",
            Descricao = "Hyper-V Virtual Ethernet Adapter"
        };
        Assert.NotNull(Redes.Converter(placa));
    }

    [Fact]
    public void Placa_desligada_loopback_ou_so_com_link_local_fica_de_fora()
    {
        Assert.Null(Redes.Converter(Placa(OperationalStatus.Down, NetworkInterfaceType.Ethernet, "192.168.0.10")));
        Assert.Null(Redes.Converter(Placa(OperationalStatus.Up, NetworkInterfaceType.Loopback, "127.0.0.1")));
        Assert.Null(Redes.Converter(Placa(OperationalStatus.Up, NetworkInterfaceType.Wireless80211, "169.254.9.9", "fe80::2")));
    }

    // ---------- Sessões ----------

    [Fact]
    public void Sessoes_de_usuario()
    {
        Assert.Equal(new SessaoUsuarioInventario(@"EMPRESA\ana", "Console", true),
            Sessoes.Converter(1, "ana", "EMPRESA", "Console", Sessoes.EstadoAtivo));
        Assert.Equal(new SessaoUsuarioInventario(@"EMPRESA\bia", "Remota", true),
            Sessoes.Converter(3, "bia", "EMPRESA", "RDP-Tcp#4", Sessoes.EstadoAtivo));
        Assert.Equal(new SessaoUsuarioInventario(@"EMPRESA\caio", "Desconhecida", false),
            Sessoes.Converter(4, "caio", "EMPRESA", "", Sessoes.EstadoDesconectado));

        Assert.Null(Sessoes.Converter(0, "SYSTEM", "NT AUTHORITY", "Services", Sessoes.EstadoDesconectado)); // sessão 0
        Assert.Null(Sessoes.Converter(2, "", "", "Console", Sessoes.EstadoAtivo)); // tela de logon, sem usuário
    }

    // ---------- Resumo (decide se reenvia) ----------

    [Fact]
    public void Resumo_ignora_horario_e_variacao_pequena_de_espaco_livre()
    {
        var a = InventarioCom(livre: 50L * 1024 * 1024 * 1024 + 10);
        var b = a with
        {
            ColetadoEm = a.ColetadoEm.AddHours(6),
            Volumes = [a.Volumes[0] with { LivreBytes = a.Volumes[0].LivreBytes + (100 * 1024 * 1024) }]
        };
        var c = a with { Softwares = [new SoftwareInventario("Novo", "1", null, null, Softwares.EscopoMaquina, "64 bits")] };

        Assert.Equal(ResumoInventario.Calcular(a), ResumoInventario.Calcular(b));
        Assert.NotEqual(ResumoInventario.Calcular(a), ResumoInventario.Calcular(c));
    }

    // ---------- Coleta real nesta máquina (Windows) ----------

    [Fact]
    public void Coleta_real_traz_o_essencial()
    {
        var inventario = new ColetorInventarioWindows(TimeProvider.System, NullLogger<ColetorInventarioWindows>.Instance).Coletar();

        Assert.True(inventario.Hardware.MemoriaTotalBytes > 0);
        Assert.True(inventario.Hardware.ProcessadoresLogicos > 0);
        Assert.False(string.IsNullOrWhiteSpace(inventario.Hardware.Processador));
        Assert.Contains(inventario.Volumes, v => v.Letra.Equals(Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
        Assert.NotEmpty(inventario.Discos);
        Assert.NotEmpty(inventario.Softwares);
        Assert.All(inventario.Volumes, v => Assert.InRange(v.LivreBytes, 0, v.TamanhoBytes));
    }

    // ---------- Apoio ----------

    private static EntradaDesinstalacao Entrada(string nome, string? versao = "1.0", string? fabricante = null, string? data = null) =>
        new(nome, versao, fabricante, data, null, null, null);

    private static PlacaRede Placa(OperationalStatus situacao, NetworkInterfaceType tipo, params string[] ips) =>
        new("Ethernet", "Intel(R) Ethernet", tipo, situacao, [0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF],
            [.. ips.Select(IPAddress.Parse)], [IPAddress.Parse("192.168.0.1"), IPAddress.Any], 1_000_000_000);

    private static InventarioAgente InventarioCom(long livre) => new(
        DateTimeOffset.UtcNow,
        new HardwareInventario("Dell Inc.", "OptiPlex", "ABC123", "CPU", 4, 8, 16L << 30),
        [],
        [],
        [new VolumeInventario("C:", null, "NTFS", 256L * 1024 * 1024 * 1024, livre)],
        [],
        []);
}
