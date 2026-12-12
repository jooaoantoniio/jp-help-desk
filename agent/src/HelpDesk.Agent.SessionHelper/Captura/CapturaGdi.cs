using System.Runtime.InteropServices;
using HelpDesk.Agent.SessionHelper.Ipc;

namespace HelpDesk.Agent.SessionHelper.Captura;

/// <summary>
/// Captura por GDI (<c>BitBlt</c> da tela para um bitmap na memória), com o cursor desenhado na própria imagem.
/// Reserva para quando o DXGI Desktop Duplication não funciona — em especial numa sessão de Área de Trabalho Remota
/// (RDP), em que a tela não é de uma placa de vídeo local (ADR-018, 4c). Mais cara que o DXGI: copia a tela inteira a
/// cada quadro e compara com a anterior para saber se mudou.
/// </summary>
public sealed class CapturaGdi : ICapturaTela
{
    private readonly MonitorSessao _monitor;
    private nint _telaDc;
    private nint _memoriaDc;
    private nint _bitmap;
    private nint _bitmapAnterior;
    private nint _bits;
    private byte[] _imagem;
    private byte[] _nova;

    public int Largura { get; }
    public int Altura { get; }
    public int Passo => Largura * 4;
    public ReadOnlySpan<byte> Imagem => _imagem;

    public CapturaGdi(MonitorSessao monitor)
    {
        CapturaTela.GarantirPixelsFisicos();
        _monitor = monitor;
        Largura = monitor.Largura;
        Altura = monitor.Altura;
        _imagem = new byte[Passo * Altura];
        _nova = new byte[Passo * Altura];
        Iniciar();
    }

    /// <summary>Monitores pela API de janelas (quando o DXGI não lista nenhum, como no RDP).</summary>
    public static List<MonitorSessao> Monitores()
    {
        CapturaTela.GarantirPixelsFisicos();
        AreaTrabalhoEntrada.Seguir();
        var retangulos = new List<(int X, int Y, int L, int A, string Nome, bool Principal)>();
        EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new InfoMonitor { Tamanho = Marshal.SizeOf<InfoMonitor>() };
            if (GetMonitorInfoW(monitor, ref info))
            {
                var r = info.Monitor;
                retangulos.Add((r.Esquerda, r.Topo, r.Direita - r.Esquerda, r.Baixo - r.Topo, info.Nome, (info.Opcoes & 1) != 0));
            }
            return true;
        }, 0);

        return [.. retangulos.OrderByDescending(r => r.Principal).Select((r, i) => new MonitorSessao(i, r.Nome, r.X, r.Y, r.L, r.A, r.Principal))];
    }

    /// <summary>Esta é uma sessão de Área de Trabalho Remota.</summary>
    public static bool SessaoRemota() => GetSystemMetrics(SmSessaoRemota) != 0;

    public bool Capturar(int esperaMs)
    {
        if (AreaTrabalhoEntrada.Seguir())
        {
            Liberar();
            Iniciar(); // o DC da tela é da área de trabalho da thread
        }

        if (!BitBlt(_memoriaDc, 0, 0, Largura, Altura, _telaDc, _monitor.X, _monitor.Y, SrcCopy | CaptureBlt))
        {
            throw new CapturaIndisponivelException($"Não foi possível copiar a tela (BitBlt: erro {Marshal.GetLastPInvokeError()}).");
        }

        DesenharCursor();
        GdiFlush();
        Marshal.Copy(_bits, _nova, 0, _nova.Length);
        if (_nova.AsSpan().SequenceEqual(_imagem))
        {
            return false;
        }

        (_imagem, _nova) = (_nova, _imagem);
        return true;
    }

    /// <summary>O cursor não vem no BitBlt: desenhado por cima, na posição e com o desenho atuais.</summary>
    private void DesenharCursor()
    {
        var info = new InfoCursor { Tamanho = Marshal.SizeOf<InfoCursor>() };
        if (!GetCursorInfo(ref info) || (info.Opcoes & CursorVisivel) == 0 || info.Cursor == 0)
        {
            return;
        }

        int pontoX = 0, pontoY = 0;
        if (GetIconInfo(info.Cursor, out var icone))
        {
            pontoX = icone.PontoX;
            pontoY = icone.PontoY;
            if (icone.Mascara != 0)
            {
                DeleteObject(icone.Mascara);
            }
            if (icone.Cor != 0)
            {
                DeleteObject(icone.Cor);
            }
        }

        DrawIconEx(_memoriaDc, info.X - _monitor.X - pontoX, info.Y - _monitor.Y - pontoY, info.Cursor, 0, 0, 0, 0, DiNormal);
    }

    private void Iniciar()
    {
        _telaDc = GetDC(0);
        _memoriaDc = _telaDc == 0 ? 0 : CreateCompatibleDC(_telaDc);
        if (_memoriaDc == 0)
        {
            Liberar();
            throw new CapturaIndisponivelException("Não foi possível abrir a tela desta sessão para captura (GDI).");
        }

        var cabecalho = new CabecalhoBitmap
        {
            Tamanho = Marshal.SizeOf<CabecalhoBitmap>(),
            Largura = Largura,
            Altura = -Altura, // de cima para baixo, como o DXGI
            Planos = 1,
            BitsPorPixel = 32,
        };
        _bitmap = CreateDIBSection(_memoriaDc, ref cabecalho, 0, out _bits, 0, 0);
        if (_bitmap == 0)
        {
            Liberar();
            throw new CapturaIndisponivelException("Não foi possível criar o bitmap da captura (GDI).");
        }
        _bitmapAnterior = SelectObject(_memoriaDc, _bitmap);
    }

    private void Liberar()
    {
        if (_memoriaDc != 0)
        {
            if (_bitmapAnterior != 0)
            {
                SelectObject(_memoriaDc, _bitmapAnterior);
            }
            DeleteDC(_memoriaDc);
        }
        if (_bitmap != 0)
        {
            DeleteObject(_bitmap);
        }
        if (_telaDc != 0)
        {
            ReleaseDC(0, _telaDc);
        }
        _memoriaDc = _bitmap = _bitmapAnterior = _telaDc = _bits = 0;
    }

    public void Dispose() => Liberar();

    // ---------- Win32 ----------

    private const uint SrcCopy = 0x00CC0020, CaptureBlt = 0x40000000;
    private const int CursorVisivel = 1, DiNormal = 3, SmSessaoRemota = 0x1000;

    private delegate bool ProcMonitor(nint monitor, nint dc, nint retangulo, nint dados);

    [StructLayout(LayoutKind.Sequential)]
    private struct Retangulo
    {
        public int Esquerda, Topo, Direita, Baixo;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct InfoMonitor
    {
        public int Tamanho;
        public Retangulo Monitor;
        public Retangulo Trabalho;
        public int Opcoes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Nome;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InfoCursor
    {
        public int Tamanho;
        public int Opcoes;
        public nint Cursor;
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InfoIcone
    {
        public int EhIcone;
        public int PontoX;
        public int PontoY;
        public nint Mascara;
        public nint Cor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CabecalhoBitmap
    {
        public int Tamanho;
        public int Largura;
        public int Altura;
        public short Planos;
        public short BitsPorPixel;
        public int Compressao, TamanhoImagem, PorMetroX, PorMetroY, CoresUsadas, CoresImportantes;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(nint dc, nint recorte, ProcMonitor procedimento, nint dados);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(nint monitor, ref InfoMonitor info);

    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(ref InfoCursor info);

    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(nint icone, out InfoIcone info);

    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(nint dc, int x, int y, nint icone, int largura, int altura, int passo, nint pincel, int opcoes);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int indice);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint janela);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint janela, nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint dc, ref CabecalhoBitmap cabecalho, uint uso, out nint bits, nint secao, uint deslocamento);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint dc, nint objeto);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint objeto);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(nint destino, int x, int y, int largura, int altura, nint origem, int xOrigem, int yOrigem, uint operacao);

    [DllImport("gdi32.dll")]
    private static extern bool GdiFlush();
}
