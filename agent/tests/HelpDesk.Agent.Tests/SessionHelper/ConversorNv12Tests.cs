using HelpDesk.Agent.SessionHelper.Codificacao;

namespace HelpDesk.Agent.Tests.SessionHelper;

public class ConversorNv12Tests
{
    private static byte[] Imagem(int largura, int altura, Func<int, int, (byte R, byte G, byte B)> cor, int passoExtra = 0)
    {
        var passo = largura * 4 + passoExtra;
        var bgra = new byte[passo * altura];
        for (var y = 0; y < altura; y++)
        {
            for (var x = 0; x < largura; x++)
            {
                var (r, g, b) = cor(x, y);
                var i = y * passo + x * 4;
                bgra[i] = b;
                bgra[i + 1] = g;
                bgra[i + 2] = r;
                bgra[i + 3] = 255;
            }
        }
        return bgra;
    }

    private static byte[] Converter(byte[] bgra, int largura, int altura, int fator = 1, int passoExtra = 0)
    {
        var (ls, hs) = ConversorNv12.TamanhoSaida(largura, altura, fator);
        var nv12 = new byte[ConversorNv12.TamanhoNv12(ls, hs)];
        ConversorNv12.Converter(bgra, largura, altura, largura * 4 + passoExtra, fator, nv12);
        return nv12;
    }

    [Theory]
    [InlineData(255, 255, 255, 235, 128, 128)] // branco
    [InlineData(0, 0, 0, 16, 128, 128)]        // preto
    [InlineData(255, 0, 0, 82, 90, 240)]       // vermelho
    [InlineData(0, 255, 0, 145, 54, 34)]       // verde
    [InlineData(0, 0, 255, 41, 240, 110)]      // azul
    public void Cores_puras_viram_os_valores_BT601_de_faixa_limitada(byte r, byte g, byte b, int y, int u, int v)
    {
        var nv12 = Converter(Imagem(4, 4, (_, _) => (r, g, b)), 4, 4);

        Assert.All(nv12[..16], valor => Assert.InRange(valor, y - 1, y + 1));
        Assert.InRange(nv12[16], u - 1, u + 1);
        Assert.InRange(nv12[17], v - 1, v + 1);
    }

    [Fact]
    public void Respeita_bytes_extras_no_fim_de_cada_linha()
    {
        // Metade de cima branca, de baixo preta; cada linha da origem tem 12 bytes de sobra.
        var bgra = Imagem(4, 4, (_, y) => y < 2 ? ((byte)255, (byte)255, (byte)255) : ((byte)0, (byte)0, (byte)0), passoExtra: 12);

        var nv12 = Converter(bgra, 4, 4, passoExtra: 12);

        Assert.All(nv12[..8], valor => Assert.Equal(235, valor));
        Assert.All(nv12[8..16], valor => Assert.Equal(16, valor));
    }

    [Fact]
    public void Reducao_pela_metade_faz_media_dos_pixels()
    {
        // Xadrez de 1 pixel preto/branco: reduzido 2x vira cinza médio.
        var bgra = Imagem(8, 8, (x, y) => (x + y) % 2 == 0 ? ((byte)255, (byte)255, (byte)255) : ((byte)0, (byte)0, (byte)0));

        var nv12 = Converter(bgra, 8, 8, fator: 2);

        Assert.Equal(4 * 4 * 3 / 2, nv12.Length);
        Assert.All(nv12[..16], valor => Assert.InRange(valor, 124, 127)); // Y do cinza 128
    }

    [Theory]
    [InlineData(1920, 1920, 1)]
    [InlineData(2560, 1920, 2)]
    [InlineData(3840, 1920, 2)]
    [InlineData(5120, 1920, 3)]
    [InlineData(1366, 1920, 1)]
    public void Fator_de_reducao_cabe_na_largura_maxima(int largura, int maxima, int esperado)
    {
        Assert.Equal(esperado, ConversorNv12.FatorReducao(largura, maxima));
    }

    [Fact]
    public void Tamanho_de_saida_e_par()
    {
        Assert.Equal((1366, 768), ConversorNv12.TamanhoSaida(1366, 768, 1));
        Assert.Equal((682, 384), ConversorNv12.TamanhoSaida(1366, 768, 2));
        Assert.Equal((1706, 960), ConversorNv12.TamanhoSaida(5120, 2880, 3));
        Assert.Equal((100, 50), ConversorNv12.TamanhoSaida(101, 51, 1));
    }

    [Fact]
    public void Buffers_pequenos_sao_recusados()
    {
        var bgra = Imagem(4, 4, (_, _) => (0, 0, 0));

        Assert.Throws<ArgumentException>(() => ConversorNv12.Converter(bgra, 4, 4, 16, 1, new byte[10]));
        Assert.Throws<ArgumentException>(() => ConversorNv12.Converter(bgra[..20], 4, 4, 16, 1, new byte[24]));
    }
}
