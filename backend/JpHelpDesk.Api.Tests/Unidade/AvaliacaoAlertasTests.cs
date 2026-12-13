using JpHelpDesk.Api.Repositories;
using JpHelpDesk.Api.Services.Agentes;

namespace JpHelpDesk.Api.Tests.Unidade;

/// <summary>Regras puras da avaliação de alertas (Fase 5d).</summary>
public class AvaliacaoAlertasTests
{
    private static readonly DateTimeOffset Inicio = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(10, 10, 0.5, true)]   // janela cheia
    [InlineData(8, 10, 1, true)]      // duas amostras perdidas ainda cobrem 3/4
    [InlineData(7, 10, 1, false)]     // poucas amostras
    [InlineData(10, 10, 3, false)]    // começou tarde: computador recém-ligado
    [InlineData(1, 1, 0.5, true)]     // regra de 1 minuto: uma amostra basta
    public void Janela_precisa_de_3_4_das_amostras_e_comecar_perto_do_inicio(int amostras, int duracao, double atrasoMinutos, bool cobre)
    {
        var janela = new JanelaRecurso(Guid.NewGuid(), amostras, 91, 99, Inicio.AddMinutes(atrasoMinutos));

        Assert.Equal(cobre, AvaliacaoAlertas.CobreAJanela(janela, Inicio, duracao));
    }

    [Theory]
    [InlineData(1, "1 minuto")]
    [InlineData(15, "15 minutos")]
    [InlineData(119, "119 minutos")]
    [InlineData(300, "5 horas")]
    [InlineData(4320, "3 dias")]
    public void Tempo_em_texto(int minutos, string esperado) =>
        Assert.Equal(esperado, AvaliacaoAlertas.Tempo(TimeSpan.FromMinutes(minutos)));

    [Fact]
    public void Minutos_no_singular_e_no_plural()
    {
        Assert.Equal("1 minuto", AvaliacaoAlertas.Minutos(1));
        Assert.Equal("10 minutos", AvaliacaoAlertas.Minutos(10));
    }
}
