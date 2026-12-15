using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Services.Agentes;

namespace JpHelpDesk.Api.Tests.Unidade;

/// <summary>ADR-021: janelas deslizantes do limite de pedidos de acesso remoto.</summary>
public class LimitePedidosAcessoRemotoTests
{
    private static readonly DateTimeOffset Agora = new(2026, 12, 15, 14, 0, 0, TimeSpan.Zero);
    private static readonly Guid Computador = Guid.NewGuid();
    private static readonly AcessoRemotoOptions.LimitePedidosOptions Padrao = new();

    private static PedidoAcessoRemoto Pedido(double segundosAtras, Guid? dispositivo = null) =>
        new(dispositivo ?? Guid.NewGuid(), Agora.AddSeconds(-segundosAtras));

    [Fact]
    public void Valores_padrao_sao_10_por_minuto_e_3_por_computador_em_10_minutos()
    {
        Assert.Equal(10, Padrao.PorTecnicoPorMinuto);
        Assert.Equal(3, Padrao.PorComputador);
        Assert.Equal(10, Padrao.JanelaComputadorMinutos);
        Assert.Equal(Agora.AddMinutes(-10), LimitePedidosAcessoRemoto.LerDesde(Agora, Padrao));
    }

    [Fact]
    public void Abaixo_dos_limites_pode_pedir()
    {
        List<PedidoAcessoRemoto> pedidos =
        [
            .. Enumerable.Range(1, 9).Select(i => Pedido(i)),          // 9 no último minuto, em outros computadores
            Pedido(100, Computador), Pedido(200, Computador)            // 2 neste computador
        ];

        Assert.Null(LimitePedidosAcessoRemoto.Verificar(pedidos, Computador, Agora, Padrao));
    }

    [Fact]
    public void Decimo_primeiro_pedido_no_minuto_e_barrado_ate_o_mais_antigo_sair_da_janela()
    {
        var pedidos = Enumerable.Range(1, 10).Select(i => Pedido(i * 5)).ToList(); // 5 s a 50 s atrás

        var bloqueio = LimitePedidosAcessoRemoto.Verificar(pedidos, Computador, Agora, Padrao);

        Assert.NotNull(bloqueio);
        Assert.Equal(TimeSpan.FromSeconds(10), bloqueio.Espera); // o de 50 s atrás sai em 10 s
        Assert.Equal("Muitos pedidos de acesso remoto no último minuto (10 no máximo). Tente de novo em 10 s.", bloqueio.Mensagem);
    }

    [Fact]
    public void Acima_do_limite_espera_ate_sobrar_vaga_e_nao_so_o_mais_antigo_sair()
    {
        // 12 na janela (ex.: o limite foi baixado de 20 para 10): precisam sair 3 para caber mais um.
        var pedidos = Enumerable.Range(1, 12).Select(i => Pedido(i * 4)).ToList(); // 4 s a 48 s atrás

        var bloqueio = LimitePedidosAcessoRemoto.Verificar(pedidos, Computador, Agora, Padrao);

        Assert.Equal(TimeSpan.FromSeconds(20), bloqueio!.Espera); // o 3º mais antigo (40 s atrás) sai em 20 s
    }

    [Fact]
    public void Pedido_com_exatamente_um_minuto_ja_saiu_da_janela()
    {
        List<PedidoAcessoRemoto> pedidos = [Pedido(60), .. Enumerable.Range(1, 9).Select(i => Pedido(i))];

        Assert.Null(LimitePedidosAcessoRemoto.Verificar(pedidos, Computador, Agora, Padrao));
    }

    [Fact]
    public void Quarto_pedido_ao_mesmo_computador_em_10_minutos_e_barrado()
    {
        List<PedidoAcessoRemoto> pedidos = [Pedido(7 * 60, Computador), Pedido(5 * 60, Computador), Pedido(60, Computador)];

        var bloqueio = LimitePedidosAcessoRemoto.Verificar(pedidos, Computador, Agora, Padrao);

        Assert.NotNull(bloqueio);
        Assert.Equal(TimeSpan.FromMinutes(3), bloqueio.Espera); // o de 7 min atrás sai em 3 min
        Assert.Equal(
            "Você já pediu acesso a este computador 3 vezes nos últimos 10 minutos. Para não incomodar o usuário, tente de novo em 3 min.",
            bloqueio.Mensagem);
    }

    [Fact]
    public void Pedidos_ao_mesmo_computador_ha_mais_de_10_minutos_nao_contam()
    {
        List<PedidoAcessoRemoto> pedidos = [Pedido(10 * 60, Computador), Pedido(5 * 60, Computador), Pedido(60, Computador)];

        Assert.Null(LimitePedidosAcessoRemoto.Verificar(pedidos, Computador, Agora, Padrao));
    }

    [Fact]
    public void Limite_por_computador_e_de_cada_computador()
    {
        var outro = Guid.NewGuid();
        List<PedidoAcessoRemoto> pedidos = [Pedido(300, outro), Pedido(200, outro), Pedido(100, outro)];

        Assert.Null(LimitePedidosAcessoRemoto.Verificar(pedidos, Computador, Agora, Padrao));
        Assert.NotNull(LimitePedidosAcessoRemoto.Verificar(pedidos, outro, Agora, Padrao));
    }

    [Fact]
    public void Com_as_duas_regras_estouradas_vale_a_espera_mais_longa()
    {
        List<PedidoAcessoRemoto> pedidos =
        [
            Pedido(50, Computador), Pedido(40, Computador), Pedido(30, Computador),
            .. Enumerable.Range(1, 7).Select(i => Pedido(i))
        ];

        var bloqueio = LimitePedidosAcessoRemoto.Verificar(pedidos, Computador, Agora, Padrao);

        Assert.NotNull(bloqueio);
        Assert.Equal(TimeSpan.FromSeconds(550), bloqueio.Espera); // computador: 600 - 50; técnico seria só 10 s
        Assert.StartsWith("Você já pediu acesso a este computador", bloqueio.Mensagem);
    }

    [Fact]
    public void Quando_o_tecnico_espera_mais_a_mensagem_e_a_do_minuto()
    {
        var limites = new AcessoRemotoOptions.LimitePedidosOptions { PorTecnicoPorMinuto = 2, PorComputador = 1, JanelaComputadorMinutos = 0 };
        List<PedidoAcessoRemoto> pedidos = [Pedido(20, Computador), Pedido(10)];

        var bloqueio = LimitePedidosAcessoRemoto.Verificar(pedidos, Computador, Agora, limites);

        Assert.NotNull(bloqueio);
        Assert.Equal(TimeSpan.FromSeconds(40), bloqueio.Espera);
        Assert.StartsWith("Muitos pedidos", bloqueio.Mensagem);
    }

    [Theory]
    [InlineData(0, 3, 20, false)]   // 20 em outros computadores: só a regra do minuto barraria
    [InlineData(10, 0, 5, true)]    // 5 neste computador: só a regra do computador barraria
    [InlineData(-1, -1, 20, true)]  // as duas barrariam
    public void Limite_menor_que_1_desliga_a_regra(int porMinuto, int porComputador, int quantidade, bool nesteComputador)
    {
        var limites = new AcessoRemotoOptions.LimitePedidosOptions { PorTecnicoPorMinuto = porMinuto, PorComputador = porComputador };
        var pedidos = Enumerable.Range(1, quantidade).Select(i => Pedido(i, nesteComputador ? Computador : null)).ToList();

        Assert.Null(LimitePedidosAcessoRemoto.Verificar(pedidos, Computador, Agora, limites));
    }

    [Fact]
    public void Limite_de_1_por_computador_usa_vez_no_singular()
    {
        var limites = new AcessoRemotoOptions.LimitePedidosOptions { PorComputador = 1 };

        var bloqueio = LimitePedidosAcessoRemoto.Verificar([Pedido(30, Computador)], Computador, Agora, limites);

        Assert.Contains("este computador 1 vez nos últimos", bloqueio!.Mensagem);
    }

    [Theory]
    [InlineData(0.2, "1 s")]
    [InlineData(25, "25 s")]
    [InlineData(25.1, "26 s")]
    [InlineData(60, "60 s")]
    [InlineData(61, "2 min")]
    [InlineData(420, "7 min")]
    public void Espera_e_formatada_em_segundos_ate_um_minuto_e_depois_em_minutos(double segundos, string esperado)
    {
        Assert.Equal(esperado, LimitePedidosAcessoRemoto.Formatar(TimeSpan.FromSeconds(segundos)));
    }
}
