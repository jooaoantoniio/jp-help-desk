namespace HelpDesk.Agent.SessionHelper.Captura;

/// <summary>Formato da imagem do ponteiro (valores do DXGI_OUTDUPL_POINTER_SHAPE_TYPE).</summary>
public enum TipoFormaPonteiro
{
    /// <summary>1 bit por pixel: máscara AND (metade de cima) e XOR (metade de baixo); a altura vem dobrada.</summary>
    Monocromatico = 1,
    /// <summary>BGRA com transparência (alpha).</summary>
    Colorido = 2,
    /// <summary>BGRA em que o alpha é máscara: 0 = substitui o pixel, 0xFF = XOR com o pixel.</summary>
    ColoridoMascarado = 4,
}

/// <summary>Imagem do ponteiro como o Windows entrega.</summary>
public sealed record FormaPonteiro(TipoFormaPonteiro Tipo, int Largura, int Altura, int Passo, byte[] Dados);

/// <summary>Ponteiro visível no monitor capturado: canto superior esquerdo da imagem (pixels do monitor) e forma.</summary>
public sealed record PonteiroTela(int X, int Y, FormaPonteiro Forma);

/// <summary>Retângulo dentro da imagem (já recortado nas bordas).</summary>
public readonly record struct Regiao(int X, int Y, int Largura, int Altura)
{
    public bool Vazia => Largura <= 0 || Altura <= 0;
}

/// <summary>
/// Desenha o ponteiro na imagem BGRA antes da codificação. A Desktop Duplication entrega a tela SEM o ponteiro (ele é
/// uma camada da placa de vídeo); sem isto, o técnico não veria onde está o mouse — nem o do usuário, nem o seu.
/// </summary>
public static class DesenhoPonteiro
{
    /// <returns>A região alterada (para restaurar a imagem original antes do próximo desenho).</returns>
    public static Regiao Desenhar(Span<byte> imagem, int largura, int altura, int passo, PonteiroTela ponteiro)
    {
        var forma = ponteiro.Forma;
        var alturaForma = forma.Tipo == TipoFormaPonteiro.Monocromatico ? forma.Altura / 2 : forma.Altura;
        var x0 = Math.Max(0, ponteiro.X);
        var y0 = Math.Max(0, ponteiro.Y);
        var x1 = Math.Min(largura, ponteiro.X + forma.Largura);
        var y1 = Math.Min(altura, ponteiro.Y + alturaForma);
        var regiao = new Regiao(x0, y0, x1 - x0, y1 - y0);
        if (regiao.Vazia)
        {
            return default;
        }

        for (var y = y0; y < y1; y++)
        {
            var fy = y - ponteiro.Y;
            var linha = imagem.Slice(y * passo, largura * 4);
            for (var x = x0; x < x1; x++)
            {
                var fx = x - ponteiro.X;
                var destino = linha.Slice(x * 4, 4);
                switch (forma.Tipo)
                {
                    case TipoFormaPonteiro.Colorido:
                        Misturar(destino, forma.Dados.AsSpan(fy * forma.Passo + fx * 4, 4));
                        break;
                    case TipoFormaPonteiro.ColoridoMascarado:
                        Mascarar(destino, forma.Dados.AsSpan(fy * forma.Passo + fx * 4, 4));
                        break;
                    case TipoFormaPonteiro.Monocromatico:
                        Monocromatico(destino, Bit(forma, fx, fy), Bit(forma, fx, fy + alturaForma));
                        break;
                }
            }
        }

        return regiao;
    }

    /// <summary>Copia a região de <paramref name="origem"/> para <paramref name="destino"/> (desfaz um desenho).</summary>
    public static void Restaurar(ReadOnlySpan<byte> origem, Span<byte> destino, int passo, Regiao regiao)
    {
        for (var y = regiao.Y; y < regiao.Y + regiao.Altura; y++)
        {
            var inicio = y * passo + regiao.X * 4;
            origem.Slice(inicio, regiao.Largura * 4).CopyTo(destino.Slice(inicio, regiao.Largura * 4));
        }
    }

    private static bool Bit(FormaPonteiro forma, int x, int y) => (forma.Dados[y * forma.Passo + x / 8] & (0x80 >> (x % 8))) != 0;

    private static void Misturar(Span<byte> destino, ReadOnlySpan<byte> fonte)
    {
        var a = fonte[3];
        for (var c = 0; c < 3; c++)
        {
            destino[c] = (byte)((fonte[c] * a + destino[c] * (255 - a) + 127) / 255);
        }
    }

    private static void Mascarar(Span<byte> destino, ReadOnlySpan<byte> fonte)
    {
        var xor = fonte[3] != 0;
        for (var c = 0; c < 3; c++)
        {
            destino[c] = xor ? (byte)(destino[c] ^ fonte[c]) : fonte[c];
        }
    }

    /// <summary>AND=0/XOR=0 preto · AND=0/XOR=1 branco · AND=1/XOR=0 transparente · AND=1/XOR=1 inverte.</summary>
    private static void Monocromatico(Span<byte> destino, bool and, bool xor)
    {
        for (var c = 0; c < 3; c++)
        {
            destino[c] = (and, xor) switch
            {
                (false, false) => 0,
                (false, true) => 255,
                (true, false) => destino[c],
                (true, true) => (byte)~destino[c],
            };
        }
    }
}

/// <summary>
/// Mantém uma cópia da tela com o ponteiro desenhado. Quando só o mouse mexe, restaura o pedaço que estava sob o
/// ponteiro (a partir da imagem original, que não tem ponteiro) e desenha na posição nova — sem copiar a tela inteira.
/// </summary>
public sealed class ComposicaoPonteiro
{
    private byte[] _composta = [];
    private Regiao _desenhado;
    private int _versao = -1;

    public bool PonteiroMudou(ICapturaTela captura) => captura.VersaoPonteiro != _versao;

    /// <param name="imagemMudou">A captura trouxe uma tela nova (copia tudo); senão só o ponteiro é refeito.</param>
    public ReadOnlySpan<byte> Compor(ICapturaTela captura, bool imagemMudou)
    {
        var original = captura.Imagem;
        if (_composta.Length != original.Length)
        {
            _composta = new byte[original.Length];
            imagemMudou = true;
        }

        if (imagemMudou)
        {
            original.CopyTo(_composta);
        }
        else if (!_desenhado.Vazia)
        {
            DesenhoPonteiro.Restaurar(original, _composta, captura.Passo, _desenhado);
        }

        _desenhado = captura.Ponteiro is { } ponteiro
            ? DesenhoPonteiro.Desenhar(_composta, captura.Largura, captura.Altura, captura.Passo, ponteiro)
            : default;
        _versao = captura.VersaoPonteiro;
        return _composta;
    }
}
