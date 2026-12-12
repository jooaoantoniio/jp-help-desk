using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.MediaFoundation;

namespace HelpDesk.Agent.SessionHelper.Codificacao;

/// <summary>O Windows não tem codificador H.264 utilizável (ex.: Windows Server sem o recurso "Media Foundation").</summary>
public sealed class CodificadorIndisponivelException(string mensagem, Exception? interna = null) : Exception(mensagem, interna);

/// <summary>
/// Codificador H.264 do próprio Windows (Media Foundation, MFT síncrono "Microsoft H264 Video Encoder"), sem
/// biblioteca nativa extra. Configurado para tempo real: perfil Baseline (todo navegador decodifica), sem quadros B,
/// modo de baixa latência, taxa constante e quadro-chave sob demanda.
/// Entrada NV12; saída Annex B com SPS/PPS em todo quadro-chave. Uma thread por vez.
/// </summary>
public sealed class CodificadorH264 : IDisposable
{
    private const int MfeTransformNeedMoreInput = unchecked((int)0xC00D6D72);
    private const int MfeTransformStreamChange = unchecked((int)0xC00D6D61);
    private const uint MftEnumFlagSyncMft = 0x1;
    private const uint MftEnumFlagLocalMft = 0x10;
    private const uint MftEnumFlagSortAndFilter = 0x40;
    private const int MftOutputStreamProvidesSamples = 0x100;
    private const int InterlaceProgressivo = 2;
    private const int PerfilH264Baseline = 66;
    private const uint ControleTaxaCbr = 0;

    private static readonly Lazy<bool> MediaFoundationIniciado = new(() =>
    {
        try
        {
            return MediaFactory.MFStartup(useLightVersion: true).Success;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false; // mfplat.dll ausente: Windows Server sem o recurso, ou edição "N" sem o Media Feature Pack
        }
    });

    /// <summary>
    /// O que fazer quando falta o Media Foundation (ADR-018, 4c: o recurso é exigido; não há vídeo alternativo).
    /// </summary>
    public static string MensagemSemMediaFoundation(bool windowsServer) => windowsServer
        ? "Este Windows Server não tem o recurso Media Foundation, necessário para o vídeo do acesso remoto. Instale como " +
          "administrador com \"Install-WindowsFeature Server-Media-Foundation\" e reinicie o computador."
        : "Este Windows não tem o Media Foundation (edição \"N\"?), necessário para o vídeo do acesso remoto. Instale o " +
          "\"Media Feature Pack\" em Configurações > Aplicativos > Recursos opcionais e reinicie o computador.";

    /// <summary>Windows Server (InstallationType = "Server" ou "Server Core").</summary>
    public static bool EhWindowsServer()
    {
        using var chave = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        return (chave?.GetValue("InstallationType") as string)?.StartsWith("Server", StringComparison.OrdinalIgnoreCase) == true;
    }

    private readonly IMFTransform _mft;
    private readonly ICodecAPI? _codecApi;
    private readonly int _tamanhoEntrada;
    private readonly long _duracaoQuadro;
    private byte[] _cabecalhoSequencia = [];
    private bool _disposed;

    public int Largura { get; }
    public int Altura { get; }
    public int QuadrosPorSegundo { get; }
    public string NomeCodificador { get; }

    public CodificadorH264(int largura, int altura, int quadrosPorSegundo, int taxaKbps)
    {
        if (largura % 2 != 0 || altura % 2 != 0 || largura < 16 || altura < 16)
        {
            throw new ArgumentException("Largura e altura devem ser pares e de pelo menos 16 pixels.");
        }

        Largura = largura;
        Altura = altura;
        QuadrosPorSegundo = quadrosPorSegundo;
        _tamanhoEntrada = ConversorNv12.TamanhoNv12(largura, altura);
        _duracaoQuadro = 10_000_000L / quadrosPorSegundo;

        if (!MediaFoundationIniciado.Value)
        {
            throw new CodificadorIndisponivelException(MensagemSemMediaFoundation(EhWindowsServer()));
        }

        (_mft, NomeCodificador) = CriarMft();
        try
        {
            // Antes dos tipos de mídia: o codificador da Microsoft só aplica baixa latência e controle de taxa se
            // vierem primeiro (depois disso ele já reservou a fila de quadros e segura ~8 quadros antes de entregar).
            _codecApi = ObterCodecApi(_mft);
            if (_codecApi is not null)
            {
                Configurar(_codecApi, CodecApi.BaixaLatencia, true);
                Configurar(_codecApi, CodecApi.QuadrosB, 0u);
                Configurar(_codecApi, CodecApi.ControleTaxa, ControleTaxaCbr);
                Configurar(_codecApi, CodecApi.TaxaMedia, (uint)(taxaKbps * 1000));
                // GOP longo: quadro-chave novo vem sob demanda (quem entra ou após perda de pacotes).
                Configurar(_codecApi, CodecApi.TamanhoGop, (uint)(quadrosPorSegundo * 10));
            }

            using (var saida = MediaFactory.MFCreateMediaType())
            {
                saida.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
                saida.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.H264);
                saida.Set(MediaTypeAttributeKeys.AvgBitrate, (uint)(taxaKbps * 1000));
                MediaFactory.MFSetAttributeSize(saida, MediaTypeAttributeKeys.FrameSize, (uint)largura, (uint)altura);
                MediaFactory.MFSetAttributeRatio(saida, MediaTypeAttributeKeys.FrameRate, (uint)quadrosPorSegundo, 1);
                MediaFactory.MFSetAttributeRatio(saida, MediaTypeAttributeKeys.PixelAspectRatio, 1, 1);
                saida.Set(MediaTypeAttributeKeys.InterlaceMode, (uint)InterlaceProgressivo);
                saida.Set(MediaTypeAttributeKeys.Mpeg2Profile, (uint)PerfilH264Baseline);
                _mft.SetOutputType(0, saida, 0);
            }

            using (var entrada = MediaFactory.MFCreateMediaType())
            {
                entrada.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
                entrada.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.NV12);
                MediaFactory.MFSetAttributeSize(entrada, MediaTypeAttributeKeys.FrameSize, (uint)largura, (uint)altura);
                MediaFactory.MFSetAttributeRatio(entrada, MediaTypeAttributeKeys.FrameRate, (uint)quadrosPorSegundo, 1);
                MediaFactory.MFSetAttributeRatio(entrada, MediaTypeAttributeKeys.PixelAspectRatio, 1, 1);
                entrada.Set(MediaTypeAttributeKeys.InterlaceMode, (uint)InterlaceProgressivo);
                _mft.SetInputType(0, entrada, 0);
            }

            AtualizarCabecalhoSequencia();
            _mft.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, UIntPtr.Zero);
            _mft.ProcessMessage(TMessageType.MessageNotifyStartOfStream, UIntPtr.Zero);
        }
        catch (SharpGenException e)
        {
            Dispose();
            throw new CodificadorIndisponivelException($"O codificador H.264 do Windows recusou a configuração ({largura}x{altura}): {e.Message}", e);
        }
    }

    /// <summary>
    /// Codifica um quadro NV12. Devolve o quadro H.264 (Annex B) ou <c>null</c> se o codificador ainda não
    /// entregou saída. <paramref name="forcarChave"/> pede um IDR neste quadro.
    /// </summary>
    public byte[]? Codificar(ReadOnlySpan<byte> nv12, long horario100ns, bool forcarChave)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (nv12.Length < _tamanhoEntrada)
        {
            throw new ArgumentException($"Quadro NV12 com {nv12.Length} bytes; esperado {_tamanhoEntrada}.", nameof(nv12));
        }

        if (forcarChave && _codecApi is not null)
        {
            Configurar(_codecApi, CodecApi.ForcarQuadroChave, 1u);
        }

        using (var amostra = MediaFactory.MFCreateSample())
        using (var buffer = MediaFactory.MFCreateMemoryBuffer(_tamanhoEntrada))
        {
            buffer.Lock(out var ponteiro, out _, out _);
            try
            {
                unsafe
                {
                    nv12[.._tamanhoEntrada].CopyTo(new Span<byte>((void*)ponteiro, _tamanhoEntrada));
                }
            }
            finally
            {
                buffer.Unlock();
            }
            buffer.CurrentLength = _tamanhoEntrada;
            amostra.AddBuffer(buffer);
            amostra.SampleTime = horario100ns;
            amostra.SampleDuration = _duracaoQuadro;
            _mft.ProcessInput(0, amostra, 0);
        }

        return ColetarSaida();
    }

    private byte[]? ColetarSaida()
    {
        using var acumulado = new MemoryStream();
        while (true)
        {
            var info = _mft.GetOutputStreamInfo(0);
            var forneceAmostra = (info.Flags & MftOutputStreamProvidesSamples) != 0;
            IMFSample? nossa = null;
            if (!forneceAmostra)
            {
                nossa = MediaFactory.MFCreateSample();
                using var buffer = MediaFactory.MFCreateMemoryBuffer(Math.Max(info.Size, _tamanhoEntrada));
                nossa.AddBuffer(buffer);
            }

            var saida = new OutputDataBuffer { StreamID = 0, Sample = nossa! };
            try
            {
                var resultado = _mft.ProcessOutput(ProcessOutputFlags.None, 1, ref saida, out _);
                if (resultado.Code == MfeTransformNeedMoreInput)
                {
                    break;
                }
                if (resultado.Code == MfeTransformStreamChange)
                {
                    using var novo = _mft.GetOutputAvailableType(0, 0);
                    _mft.SetOutputType(0, novo, 0);
                    AtualizarCabecalhoSequencia();
                    continue;
                }
                resultado.CheckError();

                using var contiguo = saida.Sample.ConvertToContiguousBuffer();
                contiguo.Lock(out var ponteiro, out _, out var tamanho);
                try
                {
                    unsafe
                    {
                        acumulado.Write(new ReadOnlySpan<byte>((void*)ponteiro, tamanho));
                    }
                }
                finally
                {
                    contiguo.Unlock();
                }
            }
            finally
            {
                if (forneceAmostra)
                {
                    saida.Sample?.Dispose();
                }
                nossa?.Dispose();
                saida.Events?.Dispose();
            }
        }

        return acumulado.Length == 0 ? null : AnnexB.ComParametros(acumulado.ToArray(), _cabecalhoSequencia);
    }

    private void AtualizarCabecalhoSequencia()
    {
        try
        {
            using var tipo = _mft.GetOutputCurrentType(0);
            _cabecalhoSequencia = tipo.GetBlob(MediaTypeAttributeKeys.MpegSequenceHeader);
        }
        catch (SharpGenException)
        {
            // Nem todo codificador publica o cabeçalho no tipo: nesse caso o SPS/PPS já vem no fluxo.
            _cabecalhoSequencia = [];
        }
    }

    private static (IMFTransform Mft, string Nome) CriarMft()
    {
        var entrada = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = VideoFormatGuids.NV12 };
        var saida = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = VideoFormatGuids.H264 };

        IMFActivateCollection colecao;
        try
        {
            colecao = MediaFactory.MFTEnumEx(TransformCategoryGuids.VideoEncoder,
                MftEnumFlagSyncMft | MftEnumFlagLocalMft | MftEnumFlagSortAndFilter, entrada, saida);
        }
        catch (SharpGenException e)
        {
            throw new CodificadorIndisponivelException("Não foi possível listar codificadores do Media Foundation.", e);
        }

        using (colecao)
        {
            foreach (var ativador in colecao)
            {
                try
                {
                    var nome = LerNome(ativador);
                    return (ativador.ActivateObject<IMFTransform>(), nome);
                }
                catch (SharpGenException)
                {
                    // Tenta o próximo.
                }
            }
        }

        throw new CodificadorIndisponivelException("Nenhum codificador H.264 do Media Foundation encontrado. " + MensagemSemMediaFoundation(EhWindowsServer()));
    }

    private static string LerNome(IMFActivate ativador)
    {
        // MFT_FRIENDLY_NAME_Attribute {314ffbae-5b41-4c95-9c19-4e7d586face3}
        try
        {
            var chave = new Guid("314ffbae-5b41-4c95-9c19-4e7d586face3");
            return ativador.GetString(chave);
        }
        catch (SharpGenException)
        {
            return "Codificador H.264";
        }
    }

    private static ICodecAPI? ObterCodecApi(IMFTransform mft)
    {
        try
        {
            return (ICodecAPI)Marshal.GetObjectForIUnknown(mft.NativePointer);
        }
        catch (InvalidCastException)
        {
            return null;
        }
    }

    private static void Configurar(ICodecAPI api, Guid propriedade, object valor)
    {
        var chave = propriedade;
        if (api.IsSupported(ref chave) != 0)
        {
            return; // Codificador sem essa opção: segue com o padrão dele.
        }
        Marshal.ThrowExceptionForHR(api.SetValue(ref chave, ref valor));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        if (_codecApi is not null)
        {
            Marshal.ReleaseComObject(_codecApi);
        }
        _mft?.Dispose();
    }

    /// <summary>Propriedades do codificador (codecapi.h do Windows SDK).</summary>
    private static class CodecApi
    {
        public static readonly Guid BaixaLatencia = new("9c27891a-ed7a-40e1-88e8-b22727a024ee");      // CODECAPI_AVLowLatencyMode
        public static readonly Guid QuadrosB = new("8d390aac-dc5c-4200-b57f-814d04babab2");           // CODECAPI_AVEncMPVDefaultBPictureCount
        public static readonly Guid ControleTaxa = new("1c0608e9-370c-4710-8a58-cb6181c42423");       // CODECAPI_AVEncCommonRateControlMode
        public static readonly Guid TaxaMedia = new("f7222374-2144-4815-b550-a37f8e12ee52");          // CODECAPI_AVEncCommonMeanBitRate
        public static readonly Guid TamanhoGop = new("95f31b26-95a4-41aa-9303-246a7fc6eef1");         // CODECAPI_AVEncMPVGOPSize
        public static readonly Guid ForcarQuadroChave = new("398c1b98-8353-475a-9ef2-8f265d260345");  // CODECAPI_AVEncVideoForceKeyFrame
    }
}

/// <summary>ICodecAPI (icodecapi.h): só os métodos até SetValue, na ordem da vtable.</summary>
[ComImport]
[Guid("901db4c7-31ce-41a2-85dc-8fa0bf41b8da")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ICodecAPI
{
    [PreserveSig] int IsSupported(ref Guid api);
    [PreserveSig] int IsModifiable(ref Guid api);
    [PreserveSig] int GetParameterRange(ref Guid api, out object minimo, out object maximo, out object passo);
    [PreserveSig] int GetParameterValues(ref Guid api, out IntPtr valores, out uint quantidade);
    [PreserveSig] int GetDefaultValue(ref Guid api, out object valor);
    [PreserveSig] int GetValue(ref Guid api, out object valor);
    [PreserveSig] int SetValue(ref Guid api, [In] ref object valor);
}
