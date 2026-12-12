using HelpDesk.Agent.SessionHelper.Captura;

namespace HelpDesk.Agent.Tests.SessionHelper;

/// <summary>Desenho do ponteiro na imagem (os três formatos do Windows) e a composição que restaura o fundo.</summary>
public class PonteiroTests
{
    private const int L = 8, A = 8, Passo = L * 4;

    private static byte[] Imagem(byte cinza) => Enumerable.Repeat(cinza, L * A * 4).ToArray();

    private static byte[] Pixel(byte[] imagem, int x, int y) => imagem.AsSpan(y * Passo + x * 4, 4).ToArray();

    [Fact]
    public void Colorido_mistura_pelo_alpha()
    {
        var imagem = Imagem(100);
        // 2x1: pixel 0 vermelho opaco, pixel 1 transparente.
        var forma = new FormaPonteiro(TipoFormaPonteiro.Colorido, 2, 1, 8, [0, 0, 255, 255, 0, 0, 255, 0]);

        var regiao = DesenhoPonteiro.Desenhar(imagem, L, A, Passo, new PonteiroTela(3, 4, forma));

        Assert.Equal(new Regiao(3, 4, 2, 1), regiao);
        Assert.Equal(new byte[] { 0, 0, 255, 100 }, Pixel(imagem, 3, 4));
        Assert.Equal(new byte[] { 100, 100, 100, 100 }, Pixel(imagem, 4, 4)); // transparente: fundo intacto
        Assert.Equal(new byte[] { 100, 100, 100, 100 }, Pixel(imagem, 2, 4));
    }

    [Fact]
    public void Colorido_mascarado_substitui_ou_inverte_por_xor()
    {
        var imagem = Imagem(0x0F);
        var forma = new FormaPonteiro(TipoFormaPonteiro.ColoridoMascarado, 2, 1, 8, [1, 2, 3, 0, 0xF0, 0xF0, 0xF0, 0xFF]);

        DesenhoPonteiro.Desenhar(imagem, L, A, Passo, new PonteiroTela(0, 0, forma));

        Assert.Equal(new byte[] { 1, 2, 3 }, Pixel(imagem, 0, 0)[..3]);
        Assert.Equal(new byte[] { 0xFF, 0xFF, 0xFF }, Pixel(imagem, 1, 0)[..3]); // 0x0F ^ 0xF0
    }

    [Fact]
    public void Monocromatico_usa_mascaras_and_e_xor()
    {
        var imagem = Imagem(0x40);
        // 4 pixels de largura, 1 de altura (dados com altura 2: AND em cima, XOR embaixo), 1 byte por linha.
        // AND 0011, XOR 0101 → preto, branco, transparente, invertido.
        var forma = new FormaPonteiro(TipoFormaPonteiro.Monocromatico, 4, 2, 1, [0b0011_0000, 0b0101_0000]);

        var regiao = DesenhoPonteiro.Desenhar(imagem, L, A, Passo, new PonteiroTela(0, 0, forma));

        Assert.Equal(new Regiao(0, 0, 4, 1), regiao);
        Assert.Equal(new byte[] { 0, 0, 0 }, Pixel(imagem, 0, 0)[..3]);
        Assert.Equal(new byte[] { 255, 255, 255 }, Pixel(imagem, 1, 0)[..3]);
        Assert.Equal(new byte[] { 0x40, 0x40, 0x40 }, Pixel(imagem, 2, 0)[..3]);
        Assert.Equal(new byte[] { 0xBF, 0xBF, 0xBF }, Pixel(imagem, 3, 0)[..3]);
    }

    [Fact]
    public void Ponteiro_parcialmente_fora_da_tela_e_recortado_e_totalmente_fora_nao_desenha()
    {
        var forma = new FormaPonteiro(TipoFormaPonteiro.Colorido, 4, 4, 16, Enumerable.Repeat((byte)255, 64).ToArray());

        Assert.Equal(new Regiao(6, 6, 2, 2), DesenhoPonteiro.Desenhar(Imagem(0), L, A, Passo, new PonteiroTela(6, 6, forma)));
        Assert.Equal(new Regiao(0, 0, 2, 2), DesenhoPonteiro.Desenhar(Imagem(0), L, A, Passo, new PonteiroTela(-2, -2, forma)));
        Assert.True(DesenhoPonteiro.Desenhar(Imagem(0), L, A, Passo, new PonteiroTela(20, 20, forma)).Vazia);
    }

    private sealed class CapturaFixa : ICapturaTela
    {
        public byte[] Original { get; } = Imagem(10);
        public int Largura => L;
        public int Altura => A;
        public int Passo => PonteiroTests.Passo;
        ReadOnlySpan<byte> ICapturaTela.Imagem => Original;
        public PonteiroTela? Ponteiro { get; set; }
        public int VersaoPonteiro { get; set; }
        public bool Capturar(int esperaMs) => false;
        public void Dispose() { }
    }

    [Fact]
    public void Composicao_redesenha_o_ponteiro_e_restaura_o_fundo_sem_tocar_na_imagem_original()
    {
        var captura = new CapturaFixa();
        var forma = new FormaPonteiro(TipoFormaPonteiro.Colorido, 1, 1, 4, [200, 200, 200, 255]);
        var composicao = new ComposicaoPonteiro();

        captura.Ponteiro = new PonteiroTela(1, 1, forma);
        captura.VersaoPonteiro = 1;
        Assert.True(composicao.PonteiroMudou(captura));
        var primeira = composicao.Compor(captura, imagemMudou: true).ToArray();
        Assert.False(composicao.PonteiroMudou(captura));
        Assert.Equal(200, Pixel(primeira, 1, 1)[0]);

        captura.Ponteiro = new PonteiroTela(5, 5, forma); // só o mouse mexeu
        captura.VersaoPonteiro = 2;
        var segunda = composicao.Compor(captura, imagemMudou: false).ToArray();

        Assert.Equal(10, Pixel(segunda, 1, 1)[0]);   // fundo restaurado
        Assert.Equal(200, Pixel(segunda, 5, 5)[0]);  // ponteiro no lugar novo
        Assert.All(captura.Original, b => Assert.Equal(10, b)); // a captura nunca é alterada

        captura.Ponteiro = null; // escondido
        captura.VersaoPonteiro = 3;
        Assert.All(composicao.Compor(captura, imagemMudou: false).ToArray(), b => Assert.Equal(10, b));
    }
}
