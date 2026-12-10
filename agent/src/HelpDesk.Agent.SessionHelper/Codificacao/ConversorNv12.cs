namespace HelpDesk.Agent.SessionHelper.Codificacao;

/// <summary>
/// Converte a imagem da tela (BGRA, 4 bytes por pixel) para NV12 (Y em resolução cheia + UV intercalado em 1/4),
/// o formato que o codificador H.264 do Windows aceita. Cores BT.601 em faixa limitada (16–235), o padrão que
/// decodificadores de navegador assumem quando o fluxo não diz outra coisa.
/// Reduz por um fator inteiro (média dos pixels) quando a tela é maior que a largura máxima pedida.
/// </summary>
public static class ConversorNv12
{
    /// <summary>Fator de redução para caber em <paramref name="larguraMaxima"/> (1, 2, 3…).</summary>
    public static int FatorReducao(int largura, int larguraMaxima) =>
        Math.Max(1, (largura + larguraMaxima - 1) / larguraMaxima);

    /// <summary>Tamanho de saída: dividido pelo fator e arredondado para baixo a par (exigência do NV12/H.264).</summary>
    public static (int Largura, int Altura) TamanhoSaida(int largura, int altura, int fator) =>
        (largura / fator & ~1, altura / fator & ~1);

    public static int TamanhoNv12(int largura, int altura) => largura * altura * 3 / 2;

    /// <summary>
    /// Converte <paramref name="bgra"/> (com <paramref name="passoOrigem"/> bytes por linha) para <paramref name="nv12"/>,
    /// que precisa ter <see cref="TamanhoNv12"/> bytes do tamanho de saída.
    /// </summary>
    public static void Converter(ReadOnlySpan<byte> bgra, int largura, int altura, int passoOrigem, int fator, Span<byte> nv12)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(fator, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(passoOrigem, largura * 4);
        var (ls, hs) = TamanhoSaida(largura, altura, fator);
        if (ls < 2 || hs < 2)
        {
            throw new ArgumentException("Imagem pequena demais para NV12.");
        }
        if (bgra.Length < passoOrigem * (altura - 1) + largura * 4)
        {
            throw new ArgumentException("Buffer BGRA menor que a imagem.", nameof(bgra));
        }
        if (nv12.Length < TamanhoNv12(ls, hs))
        {
            throw new ArgumentException("Buffer NV12 menor que a imagem de saída.", nameof(nv12));
        }

        var planoY = nv12[..(ls * hs)];
        var planoUv = nv12[(ls * hs)..TamanhoNv12(ls, hs)];
        var area = fator * fator;

        // Percorre blocos 2x2 de saída: 4 valores de Y e um par U/V com a média das 4 cores.
        for (var oy = 0; oy < hs; oy += 2)
        {
            for (var ox = 0; ox < ls; ox += 2)
            {
                int somaR = 0, somaG = 0, somaB = 0;
                for (var dy = 0; dy < 2; dy++)
                {
                    for (var dx = 0; dx < 2; dx++)
                    {
                        var (r, g, b) = Pixel(bgra, passoOrigem, (ox + dx) * fator, (oy + dy) * fator, fator, area);
                        planoY[(oy + dy) * ls + ox + dx] = (byte)(((66 * r + 129 * g + 25 * b + 128) >> 8) + 16);
                        somaR += r;
                        somaG += g;
                        somaB += b;
                    }
                }

                int mr = (somaR + 2) >> 2, mg = (somaG + 2) >> 2, mb = (somaB + 2) >> 2;
                var indiceUv = oy / 2 * ls + ox;
                planoUv[indiceUv] = Limitar(((-38 * mr - 74 * mg + 112 * mb + 128) >> 8) + 128);
                planoUv[indiceUv + 1] = Limitar(((112 * mr - 94 * mg - 18 * mb + 128) >> 8) + 128);
            }
        }
    }

    /// <summary>Cor média do bloco fator×fator que começa em (x, y) da origem.</summary>
    private static (int R, int G, int B) Pixel(ReadOnlySpan<byte> bgra, int passo, int x, int y, int fator, int area)
    {
        if (fator == 1)
        {
            var i = y * passo + x * 4;
            return (bgra[i + 2], bgra[i + 1], bgra[i]);
        }

        int r = 0, g = 0, b = 0;
        for (var dy = 0; dy < fator; dy++)
        {
            var linha = (y + dy) * passo + x * 4;
            for (var dx = 0; dx < fator; dx++)
            {
                var i = linha + dx * 4;
                b += bgra[i];
                g += bgra[i + 1];
                r += bgra[i + 2];
            }
        }
        return ((r + area / 2) / area, (g + area / 2) / area, (b + area / 2) / area);
    }

    private static byte Limitar(int valor) => (byte)Math.Clamp(valor, 0, 255);
}
