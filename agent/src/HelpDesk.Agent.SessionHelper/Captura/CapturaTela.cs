using HelpDesk.Agent.SessionHelper.Ipc;
using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace HelpDesk.Agent.SessionHelper.Captura;

/// <summary>Fonte de imagens da tela (abstração para testar o laço do helper sem placa de vídeo).</summary>
public interface ICapturaTela : IDisposable
{
    int Largura { get; }
    int Altura { get; }
    /// <summary>Bytes por linha de <see cref="Imagem"/>.</summary>
    int Passo { get; }
    /// <summary>Última imagem capturada (BGRA). Válida até a próxima chamada de <see cref="Capturar"/>.</summary>
    ReadOnlySpan<byte> Imagem { get; }

    /// <summary>
    /// Espera até <paramref name="esperaMs"/> por uma imagem nova. <c>true</c> se <see cref="Imagem"/> mudou;
    /// <c>false</c> se a tela não mudou nesse tempo (a imagem anterior continua válida).
    /// </summary>
    bool Capturar(int esperaMs);

    /// <summary>Ponteiro do mouse visível neste monitor (<c>null</c>: escondido ou em outro monitor).</summary>
    PonteiroTela? Ponteiro => null;

    /// <summary>Muda sempre que o ponteiro se move, muda de forma ou some (para redesenhar sem a tela mudar).</summary>
    int VersaoPonteiro => 0;
}

/// <summary>A captura não é possível nesta sessão (sem área de trabalho interativa, driver sem suporte, etc.).</summary>
public sealed class CapturaIndisponivelException(string mensagem, Exception? interna = null) : Exception(mensagem, interna);

/// <summary>
/// Captura por DXGI Desktop Duplication: o Windows entrega só quando a tela muda, direto da placa de vídeo, com
/// custo baixo. Precisa rodar na sessão do usuário (a sessão 0 do serviço não tem tela). A imagem não inclui o
/// ponteiro do mouse: a posição e a forma vêm à parte (<see cref="Ponteiro"/>) e o helper o desenha. Ao trocar de resolução ou de área de trabalho, a duplicação é recriada sozinha — na área de trabalho que estiver na tela (<see cref="AreaTrabalhoEntrada"/>), inclusive a segura quando o helper roda como SYSTEM.
/// </summary>
public sealed partial class CapturaTela : ICapturaTela
{
    private const int DxgiErrorWaitTimeout = unchecked((int)0x887A0027);
    private const int DxgiErrorAccessLost = unchecked((int)0x887A0026);

    private readonly int _indiceMonitor;
    private ID3D11Device? _dispositivo;
    private ID3D11DeviceContext? _contexto;
    private IDXGIOutputDuplication? _duplicacao;
    private ID3D11Texture2D? _intermediaria;
    private byte[] _imagem = [];
    private (int X, int Y, bool Visivel) _posicaoPonteiro;
    private FormaPonteiro? _formaPonteiro;

    public int Largura { get; private set; }
    public int Altura { get; private set; }
    public int Passo => Largura * 4;
    public ReadOnlySpan<byte> Imagem => _imagem;
    public PonteiroTela? Ponteiro { get; private set; }
    public int VersaoPonteiro { get; private set; }

    public CapturaTela(int indiceMonitor)
    {
        GarantirPixelsFisicos();
        _indiceMonitor = indiceMonitor;
        Iniciar();
    }

    /// <summary>
    /// Captura do monitor: DXGI; numa sessão de Área de Trabalho Remota em que o DXGI não funciona, GDI
    /// (<see cref="CapturaGdi"/>, ADR-018 4c).
    /// </summary>
    public static ICapturaTela Abrir(int indiceMonitor)
    {
        if (CapturaGdi.SessaoRemota() && Monitores().Count == 0)
        {
            return new CapturaGdi(MonitorGdi(indiceMonitor));
        }

        try
        {
            return new CapturaTela(indiceMonitor);
        }
        catch (CapturaIndisponivelException) when (CapturaGdi.SessaoRemota())
        {
            return new CapturaGdi(MonitorGdi(indiceMonitor));
        }
    }

    /// <summary>Monitores pelo DXGI; sem nenhum numa sessão remota, pela API de janelas.</summary>
    public static List<MonitorSessao> MonitoresDaSessao()
    {
        var dxgi = Monitores();
        return dxgi.Count == 0 && CapturaGdi.SessaoRemota() ? CapturaGdi.Monitores() : dxgi;
    }

    private static MonitorSessao MonitorGdi(int indice) =>
        CapturaGdi.Monitores().FirstOrDefault(m => m.Indice == indice)
        ?? throw new CapturaIndisponivelException($"Monitor {indice} não encontrado nesta sessão.");

    /// <summary>Monitores ligados à área de trabalho, na ordem usada por <see cref="CapturaTela(int)"/>.</summary>
    public static List<MonitorSessao> Monitores()
    {
        GarantirPixelsFisicos();
        AreaTrabalhoEntrada.Seguir();
        var lista = new List<MonitorSessao>();
        using var fabrica = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        foreach (var (a, s) in Saidas(fabrica))
        {
            using var adaptador = Adaptador(fabrica, a);
            using var saida = Saida(adaptador, s);
            var d = saida.Description;
            var r = d.DesktopCoordinates;
            lista.Add(new MonitorSessao(lista.Count, d.DeviceName, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top,
                Principal: r.Left == 0 && r.Top == 0));
        }
        return lista;
    }

    public bool Capturar(int esperaMs)
    {
        // Tela de login/bloqueio/UAC entrou ou saiu: a duplicação é da área de trabalho anterior (só como SYSTEM).
        if (AreaTrabalhoEntrada.Seguir())
        {
            Liberar();
        }

        if (_duplicacao is null)
        {
            Iniciar();
        }

        var resultado = _duplicacao!.AcquireNextFrame((uint)esperaMs, out var info, out var recurso);
        if (resultado.Code == DxgiErrorWaitTimeout)
        {
            return false;
        }
        if (resultado.Code == DxgiErrorAccessLost)
        {
            // Resolução mudou, tela de bloqueio/UAC, troca de usuário: recria na próxima chamada.
            Liberar();
            return false;
        }
        resultado.CheckError();

        try
        {
            AtualizarPonteiro(info);

            // LastPresentTime = 0: nenhuma imagem nova (só o mouse mexeu, ou o primeiro quadro, que vem vazio).
            if (info.LastPresentTime == 0)
            {
                return false;
            }

            using var textura = recurso.QueryInterface<ID3D11Texture2D>();
            _contexto!.CopyResource(_intermediaria!, textura);
            var mapa = _contexto.Map(_intermediaria!, 0, MapMode.Read);
            try
            {
                unsafe
                {
                    var origem = (byte*)mapa.DataPointer;
                    for (var y = 0; y < Altura; y++)
                    {
                        new ReadOnlySpan<byte>(origem + (long)y * mapa.RowPitch, Passo).CopyTo(_imagem.AsSpan(y * Passo, Passo));
                    }
                }
            }
            finally
            {
                _contexto.Unmap(_intermediaria!, 0);
            }
            return true;
        }
        finally
        {
            recurso.Dispose();
            _duplicacao.ReleaseFrame();
        }
    }

    /// <summary>
    /// O Windows só informa o ponteiro quando ele muda (LastMouseUpdateTime ≠ 0): a posição vem na hora; a forma só
    /// quando muda (seta → mão → texto) e é lida com GetFramePointerShape.
    /// </summary>
    private void AtualizarPonteiro(OutduplFrameInfo info)
    {
        if (info.LastMouseUpdateTime == 0)
        {
            return;
        }

        _posicaoPonteiro = (info.PointerPosition.Position.X, info.PointerPosition.Position.Y, info.PointerPosition.Visible);
        if (info.PointerShapeBufferSize > 0)
        {
            var dados = new byte[info.PointerShapeBufferSize];
            unsafe
            {
                fixed (byte* p = dados)
                {
                    var r = _duplicacao!.GetFramePointerShape(info.PointerShapeBufferSize, (nint)p, out _, out var forma);
                    if (r.Success && Enum.IsDefined((TipoFormaPonteiro)forma.Type) && forma.Width > 0 && forma.Height > 0)
                    {
                        _formaPonteiro = new FormaPonteiro((TipoFormaPonteiro)forma.Type, (int)forma.Width, (int)forma.Height, (int)forma.Pitch, dados);
                    }
                }
            }
        }

        Ponteiro = _posicaoPonteiro.Visivel && _formaPonteiro is { } f ? new PonteiroTela(_posicaoPonteiro.X, _posicaoPonteiro.Y, f) : null;
        VersaoPonteiro++;
    }

    private void Iniciar()
    {
        using var fabrica = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        var saidas = Saidas(fabrica);
        if (_indiceMonitor >= saidas.Count)
        {
            throw new CapturaIndisponivelException($"Monitor {_indiceMonitor} não encontrado nesta sessão ({saidas.Count} monitor(es)).");
        }

        var adaptador = Adaptador(fabrica, saidas[_indiceMonitor].Adaptador);
        var saida = Saida(adaptador, saidas[_indiceMonitor].Saida);
        try
        {
            D3D11.D3D11CreateDevice(adaptador, DriverType.Unknown, DeviceCreationFlags.BgraSupport,
                [FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0], out _dispositivo, out _contexto).CheckError();

            using var saida1 = saida.QueryInterface<IDXGIOutput1>();
            _duplicacao = saida1.DuplicateOutput(_dispositivo);

            // Tamanho real da imagem (pixels físicos), não o da área de trabalho, que pode vir em escala de DPI.
            var modo = _duplicacao.Description.ModeDescription;
            Largura = (int)modo.Width;
            Altura = (int)modo.Height;

            _intermediaria = _dispositivo!.CreateTexture2D(new Texture2DDescription
            {
                Width = (uint)Largura,
                Height = (uint)Altura,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Staging,
                BindFlags = BindFlags.None,
                CPUAccessFlags = CpuAccessFlags.Read,
            });

            if (_imagem.Length != Passo * Altura)
            {
                _imagem = new byte[Passo * Altura];
            }
        }
        catch (SharpGenException e)
        {
            Liberar();
            if (AreaTrabalhoEntrada.NomeAtual() is null)
            {
                throw new CapturaIndisponivelException(
                    "A área de trabalho segura (tela de bloqueio, login ou UAC) está na tela; só o agente instalado como serviço consegue vê-la.", e);
            }
            throw new CapturaIndisponivelException($"Não foi possível capturar a tela do monitor {_indiceMonitor}: {e.Message}", e);
        }
        finally
        {
            saida.Dispose();
            adaptador.Dispose();
        }
    }

    /// <summary>Índices (adaptador, saída) das saídas ligadas à área de trabalho, em ordem.</summary>
    private static List<(uint Adaptador, uint Saida)> Saidas(IDXGIFactory1 fabrica)
    {
        var lista = new List<(uint, uint)>();
        for (uint a = 0; fabrica.EnumAdapters1(a, out var adaptador).Success; a++)
        {
            using (adaptador)
            {
                for (uint s = 0; adaptador.EnumOutputs(s, out var saida).Success; s++)
                {
                    using (saida)
                    {
                        if (saida.Description.AttachedToDesktop)
                        {
                            lista.Add((a, s));
                        }
                    }
                }
            }
        }
        return lista;
    }

    private static IDXGIAdapter1 Adaptador(IDXGIFactory1 fabrica, uint indice)
    {
        fabrica.EnumAdapters1(indice, out var adaptador).CheckError();
        return adaptador;
    }

    private static IDXGIOutput Saida(IDXGIAdapter1 adaptador, uint indice)
    {
        adaptador.EnumOutputs(indice, out var saida).CheckError();
        return saida;
    }

    private void Liberar()
    {
        _intermediaria?.Dispose();
        _intermediaria = null;
        _duplicacao?.Dispose();
        _duplicacao = null;
        _contexto?.Dispose();
        _contexto = null;
        _dispositivo?.Dispose();
        _dispositivo = null;
    }

    public void Dispose() => Liberar();

    /// <summary>
    /// Coordenadas e tamanhos em pixels físicos (per-monitor DPI v2). Sem isso, com escala de 150% o Windows informa
    /// 1280x720 para uma tela 1920x1080 — e o clique do técnico cairia no lugar errado. Vale para o processo todo;
    /// se já estiver definido (manifesto ou chamada anterior), o Windows mantém o que está.
    /// </summary>
    internal static void GarantirPixelsFisicos() => _ = SetProcessDpiAwarenessContext(DpiPorMonitorV2);

    private static readonly nint DpiPorMonitorV2 = -4; // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static partial bool SetProcessDpiAwarenessContext(nint contexto);
}
