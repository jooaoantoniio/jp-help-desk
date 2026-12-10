using HelpDesk.Agent.SessionHelper.Codificacao;
using SharpGen.Runtime;
using Vortice.MediaFoundation;

namespace HelpDesk.Agent.Tests.SessionHelper;

/// <summary>Codificador real do Windows; o resultado é conferido decodificando de volta com o decodificador do Windows.</summary>
public class CodificadorH264Tests
{
    private const int Largura = 640;
    private const int Altura = 360;
    private const int Qps = 15;

    private static CodificadorH264 Criar()
    {
        try
        {
            return new CodificadorH264(Largura, Altura, Qps, 1500);
        }
        catch (CodificadorIndisponivelException e)
        {
            Assert.Skip("Media Foundation sem codificador H.264 nesta máquina: " + e.Message);
            throw;
        }
    }

    /// <summary>Quadro NV12 com luminância uniforme <paramref name="y"/> e uma faixa clara que anda com <paramref name="n"/>.</summary>
    private static byte[] Quadro(int n, byte y = 100)
    {
        var nv12 = new byte[ConversorNv12.TamanhoNv12(Largura, Altura)];
        Array.Fill(nv12, y, 0, Largura * Altura);
        Array.Fill(nv12, (byte)128, Largura * Altura, Largura * Altura / 2);
        for (var linha = 0; linha < Altura; linha++)
        {
            var x0 = n * 8 % (Largura - 32);
            Array.Fill(nv12, (byte)200, linha * Largura + x0, 32);
        }
        return nv12;
    }

    private static long Horario(int n) => n * 10_000_000L / Qps;

    [Fact]
    public void Primeiro_quadro_e_chave_com_SPS_PPS_e_os_seguintes_nao()
    {
        using var codificador = Criar();
        var quadros = new List<byte[]>();

        for (var n = 0; n < 15; n++)
        {
            if (codificador.Codificar(Quadro(n), Horario(n), forcarChave: n == 0) is { } q)
            {
                quadros.Add(q);
            }
        }

        Assert.True(quadros.Count >= 12, $"Só {quadros.Count} quadros saíram de 15 (baixa latência deveria entregar quase todos).");
        var tipos = AnnexB.TiposNal(quadros[0]);
        Assert.Contains(AnnexB.NalSps, tipos);
        Assert.Contains(AnnexB.NalPps, tipos);
        Assert.Contains(AnnexB.NalIdr, tipos);
        Assert.All(quadros.Skip(1), q => Assert.False(AnnexB.EhQuadroChave(q)));
    }

    [Fact]
    public void Pedido_de_quadro_chave_gera_IDR_com_parametros()
    {
        using var codificador = Criar();
        for (var n = 0; n < 10; n++)
        {
            codificador.Codificar(Quadro(n), Horario(n), forcarChave: n == 0);
        }

        byte[]? pedido = null;
        for (var n = 10; n < 13 && pedido is null; n++)
        {
            pedido = codificador.Codificar(Quadro(n), Horario(n), forcarChave: n == 10);
        }

        Assert.NotNull(pedido);
        Assert.True(AnnexB.EhQuadroChave(pedido), "O quadro pedido como chave não trouxe IDR.");
        Assert.Contains(AnnexB.NalSps, AnnexB.TiposNal(pedido));
    }

    [Fact]
    public void Video_gerado_decodifica_no_decodificador_do_Windows_com_tamanho_e_brilho_certos()
    {
        using var codificador = Criar();
        using var decodificador = new DecodificadorH264Teste(Largura, Altura);
        byte[]? decodificado = null;

        for (var n = 0; n < 10; n++)
        {
            if (codificador.Codificar(Quadro(n, y: 60), Horario(n), forcarChave: n == 0) is { } q)
            {
                decodificado = decodificador.Decodificar(q, Horario(n)) ?? decodificado;
            }
        }
        decodificado = decodificador.Drenar() ?? decodificado;

        Assert.NotNull(decodificado);
        Assert.True(decodificado.Length >= Largura * Altura * 3 / 2);
        // Fundo Y=60 e faixa Y=200 de 32 px: média esperada ≈ 60 + 140·32/640 = 67.
        var media = decodificado.Take(Largura * Altura).Average(b => (double)b);
        Assert.InRange(media, 62, 72);
    }

    [Fact]
    public void Tamanho_impar_e_recusado()
    {
        Assert.Throws<ArgumentException>(() => new CodificadorH264(641, 360, Qps, 1500));
    }

    [Fact]
    public void Quadro_menor_que_o_esperado_e_recusado()
    {
        using var codificador = Criar();

        Assert.Throws<ArgumentException>(() => codificador.Codificar(new byte[100], 0, false));
    }

    /// <summary>Decodificador H.264 do Windows (MFT), só para conferir o codificador. Devolve NV12.</summary>
    private sealed class DecodificadorH264Teste : IDisposable
    {
        private const int NeedMoreInput = unchecked((int)0xC00D6D72);
        private const int StreamChange = unchecked((int)0xC00D6D61);
        private readonly IMFTransform _mft;

        public DecodificadorH264Teste(int largura, int altura)
        {
            var entrada = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = VideoFormatGuids.H264 };
            using var colecao = MediaFactory.MFTEnumEx(TransformCategoryGuids.VideoDecoder, 0x1 | 0x10 | 0x40, entrada, null);
            _mft = colecao.First().ActivateObject<IMFTransform>();

            using var tipoEntrada = MediaFactory.MFCreateMediaType();
            tipoEntrada.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
            tipoEntrada.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.H264);
            MediaFactory.MFSetAttributeSize(tipoEntrada, MediaTypeAttributeKeys.FrameSize, (uint)largura, (uint)altura);
            _mft.SetInputType(0, tipoEntrada, 0);
            DefinirSaidaNv12();
        }

        private void DefinirSaidaNv12()
        {
            for (var i = 0; ; i++)
            {
                using var tipo = _mft.GetOutputAvailableType(0, i);
                if (tipo.GetGUID(MediaTypeAttributeKeys.Subtype) == VideoFormatGuids.NV12)
                {
                    _mft.SetOutputType(0, tipo, 0);
                    return;
                }
            }
        }

        /// <summary>Fim do fluxo: o decodificador entrega os quadros que ainda segura na fila de reordenação.</summary>
        public byte[]? Drenar()
        {
            _mft.ProcessMessage(TMessageType.MessageCommandDrain, UIntPtr.Zero);
            return ColetarSaida();
        }

        public byte[]? Decodificar(byte[] annexB, long horario)
        {
            using (var amostra = MediaFactory.MFCreateSample())
            using (var buffer = MediaFactory.MFCreateMemoryBuffer(annexB.Length))
            {
                buffer.Lock(out var p, out _, out _);
                System.Runtime.InteropServices.Marshal.Copy(annexB, 0, p, annexB.Length);
                buffer.Unlock();
                buffer.CurrentLength = annexB.Length;
                amostra.AddBuffer(buffer);
                amostra.SampleTime = horario;
                _mft.ProcessInput(0, amostra, 0);
            }

            return ColetarSaida();
        }

        private byte[]? ColetarSaida()
        {
            byte[]? ultimo = null;
            while (true)
            {
                var info = _mft.GetOutputStreamInfo(0);
                using var nossa = MediaFactory.MFCreateSample();
                using var buffer = MediaFactory.MFCreateMemoryBuffer(Math.Max(info.Size, 1));
                nossa.AddBuffer(buffer);
                var saida = new OutputDataBuffer { StreamID = 0, Sample = nossa };
                var r = _mft.ProcessOutput(ProcessOutputFlags.None, 1, ref saida, out _);
                if (r.Code == NeedMoreInput)
                {
                    return ultimo;
                }
                if (r.Code == StreamChange)
                {
                    DefinirSaidaNv12();
                    continue;
                }
                r.CheckError();
                using var contiguo = nossa.ConvertToContiguousBuffer();
                contiguo.Lock(out var dados, out _, out var tamanho);
                ultimo = new byte[tamanho];
                System.Runtime.InteropServices.Marshal.Copy(dados, ultimo, 0, tamanho);
                contiguo.Unlock();
            }
        }

        public void Dispose() => _mft.Dispose();
    }
}
