using System.Runtime.InteropServices;

namespace HelpDesk.Agent.SessionHelper.Barra;

/// <summary>Barra visível na tela do usuário enquanto o acesso remoto estiver ativo.</summary>
public interface IBarraSessao : IDisposable
{
    /// <summary>O controle foi retirado em outra barra (outra área de trabalho): esta passa a dizer "está vendo".</summary>
    void MostrarSemControle()
    {
    }
}

/// <summary>A barra não pôde ser criada: o helper não transmite sem ela.</summary>
public sealed class BarraIndisponivelException(string mensagem) : Exception(mensagem);

/// <summary>
/// Barra "Acesso remoto: &lt;técnico&gt; está vendo esta tela [Encerrar]" — ou "está CONTROLANDO esta tela [Só ver] [Encerrar]"
/// quando o usuário permitiu mouse e teclado —, sempre por cima, no alto da tela principal. "Só ver" tira o controle
/// sem encerrar (ADR-017).
/// Janela Win32 pura (sem WinForms/WPF: não aumenta o executável self-contained), numa thread própria com o laço de
/// mensagens. Não fecha por Alt+F4 nem some da tela: só o botão "Encerrar" (que encerra a sessão) ou o fim da sessão.
/// </summary>
/// <remarks>
/// A barra aparece também na imagem enviada ao técnico — de propósito: os dois veem o mesmo aviso.
/// </remarks>
public sealed partial class BarraSessao : IBarraSessao
{
    /// <summary>Classe da janela (os testes a procuram por este prefixo).</summary>
    public const string PrefixoClasse = "JpHelpDesk.BarraSessao.";

    private const int IdBotao = 1;
    private const int IdSoVer = 2;
    private const int LarguraBase = 560;
    private const int LarguraBaseControle = 700;
    /// <summary>"NÃO ASSISTIDO (sem pedir licença)" a mais no texto.</summary>
    private const int LarguraExtraNaoAssistido = 260;
    private const int AlturaBase = 44;
    private const uint CorFundo = 0x0010_4C0F; // BGR de #0f4c81 (cor do HelpDesk)
    private const uint CorTexto = 0x00FF_FFFF;

    private readonly string _nome;
    private readonly bool _naoAssistido;
    private readonly Action _aoEncerrar;
    private readonly Action? _aoRetirarControle;
    private readonly nint _areaTrabalho;
    private readonly string _classe = PrefixoClasse + Guid.NewGuid().ToString("N");
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _pronta = new();
    private readonly WndProc _procedimento; // referência mantida: o Windows chama este delegate
    private Exception? _falha;
    private nint _janela;
    private nint _rotulo;
    private nint _botaoSoVer;
    private nint _fonte;
    private nint _pincel;
    private int _encerrada;
    private int _controleRetirado;
    private volatile bool _fechando;

    /// <param name="opcoes">Nome do técnico (mostrado na barra) e se o acesso foi sem aceite.</param>
    /// <param name="aoEncerrar">Chamado (uma vez, da thread da barra) quando o usuário clica "Encerrar".</param>
    /// <param name="aoRetirarControle">
    /// Com valor, o técnico pode controlar: a barra diz "está controlando" e mostra "Só ver", que chama esta ação (uma vez).
    /// </param>
    /// <param name="areaTrabalho">
    /// Handle de outra área de trabalho onde criar a janela (ex.: Winlogon, aberta por <see cref="Captura.AreaTrabalhoEntrada.Abrir"/>);
    /// 0 = a do processo.
    /// </param>
    /// <exception cref="BarraIndisponivelException">Não foi possível criar a janela (ex.: sem área de trabalho).</exception>
    public BarraSessao(OpcoesBarra opcoes, Action aoEncerrar, Action? aoRetirarControle = null, nint areaTrabalho = 0)
    {
        _areaTrabalho = areaTrabalho;
        _nome = opcoes.NomeTecnico;
        _naoAssistido = opcoes.NaoAssistido;
        _aoEncerrar = aoEncerrar;
        _aoRetirarControle = aoRetirarControle;
        _procedimento = Procedimento;
        _thread = new Thread(Executar) { IsBackground = true, Name = "BarraSessao" };
        if (areaTrabalho == 0)
        {
            _thread.SetApartmentState(ApartmentState.STA);
        }
        // Em outra área de trabalho, a thread fica MTA: o STA inicializa o COM, que cria uma janela oculta na thread — e
        // SetThreadDesktop recusa thread que já tem janela (erro 170). Os controles Win32 da barra não usam COM.
        _thread.Start();
        _pronta.Wait();
        if (_falha is not null)
        {
            _thread.Join();
            throw _falha;
        }
    }

    /// <summary>Janela da barra (para testes e diagnóstico).</summary>
    public nint Janela => _janela;

    /// <summary>Texto mostrado agora.</summary>
    public string Texto => TextoPara(Controlando);

    private bool Controlando => _aoRetirarControle is not null && Volatile.Read(ref _controleRetirado) == 0;

    internal string TextoPara(bool controlando) =>
        $"Acesso remoto{(_naoAssistido ? " NÃO ASSISTIDO (sem pedir licença)" : "")}: {_nome} está {(controlando ? "CONTROLANDO" : "vendo")} esta tela";

    private void Executar()
    {
        try
        {
            // A janela pertence à área de trabalho da thread que a cria: troca antes de criar qualquer janela.
            if (_areaTrabalho != 0 && !Captura.AreaTrabalhoEntrada.Usar(_areaTrabalho))
            {
                throw Falha("SetThreadDesktop");
            }
            Criar();
        }
        catch (Exception e)
        {
            _falha = e as BarraIndisponivelException ?? new BarraIndisponivelException(e.Message);
            Liberar();
            _pronta.Set();
            return;
        }

        _pronta.Set();
        while (GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            TranslateMessage(in msg);
            DispatchMessageW(in msg);
        }

        Liberar();
    }

    private void Criar()
    {
        var instancia = GetModuleHandleW(null);
        _pincel = CreateSolidBrush(CorFundo);
        var nomeClasse = Marshal.StringToHGlobalUni(_classe);
        try
        {
            var classe = new WndClassEx
            {
                Tamanho = (uint)Marshal.SizeOf<WndClassEx>(),
                Procedimento = Marshal.GetFunctionPointerForDelegate(_procedimento),
                Instancia = instancia,
                Cursor = LoadCursorW(0, IdcSeta),
                Fundo = _pincel,
                NomeClasse = nomeClasse
            };
            if (RegisterClassExW(in classe) == 0)
            {
                throw Falha("RegisterClassEx");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(nomeClasse);
        }

        var dpi = (int)GetDpiForSystem();
        int Escala(int valor) => valor * dpi / 96;
        var (largura, altura) = (Escala((_aoRetirarControle is null ? LarguraBase : LarguraBaseControle) + (_naoAssistido ? LarguraExtraNaoAssistido : 0)),
            Escala(AlturaBase));
        var x = (GetSystemMetrics(SmCxScreen) - largura) / 2;

        _janela = CreateWindowExW(WsExTopmost | WsExToolWindow | WsExNoActivate, _classe, "JP Help Desk — acesso remoto",
            WsPopup | WsClipChildren | WsBorder, x, 0, largura, altura, 0, 0, instancia, 0);
        if (_janela == 0)
        {
            throw Falha("CreateWindowEx");
        }

        _fonte = CreateFontW(-Escala(15), 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        var margem = Escala(10);
        var larguraBotao = Escala(96);
        var botoes = _aoRetirarControle is null ? 1 : 2;
        _rotulo = CreateWindowExW(0, "STATIC", Texto, WsChild | WsVisible | SsLeft | SsCenterImage | SsEndEllipsis,
            margem, 0, largura - botoes * (larguraBotao + margem) - 2 * margem, altura - 2, _janela, 0, instancia, 0);
        var botao = CreateWindowExW(0, "BUTTON", "Encerrar", WsChild | WsVisible | WsTabStop | BsPushButton,
            largura - larguraBotao - margem, Escala(7), larguraBotao, altura - Escala(16), _janela, IdBotao, instancia, 0);
        if (_aoRetirarControle is not null)
        {
            _botaoSoVer = CreateWindowExW(0, "BUTTON", "Só ver", WsChild | WsVisible | WsTabStop | BsPushButton,
                largura - 2 * (larguraBotao + margem), Escala(7), larguraBotao, altura - Escala(16), _janela, IdSoVer, instancia, 0);
        }
        if (_rotulo == 0 || botao == 0 || (_aoRetirarControle is not null && _botaoSoVer == 0))
        {
            throw Falha("CreateWindowEx (controles)");
        }

        SendMessageW(_rotulo, WmSetFont, _fonte, 1);
        SendMessageW(botao, WmSetFont, _fonte, 1);
        if (_botaoSoVer != 0)
        {
            SendMessageW(_botaoSoVer, WmSetFont, _fonte, 1);
        }

        ShowWindow(_janela, SwShowNoActivate);
        UpdateWindow(_janela);

        // Programas em tela cheia podem tentar ficar por cima: a barra se reafirma a cada 2 s.
        SetTimer(_janela, 1, 2000, 0);
    }

    private nint Procedimento(nint janela, uint mensagem, nint wParam, nint lParam)
    {
        switch (mensagem)
        {
            case WmCommand when (wParam & 0xFFFF) == IdSoVer:
                if (_aoRetirarControle is not null && Interlocked.Exchange(ref _controleRetirado, 1) == 0)
                {
                    ShowWindow(_botaoSoVer, SwHide);
                    SetWindowTextW(_rotulo, TextoPara(controlando: false));
                    _aoRetirarControle();
                }
                return 0;

            case WmSemControle:
                if (_aoRetirarControle is not null)
                {
                    Interlocked.Exchange(ref _controleRetirado, 1);
                    ShowWindow(_botaoSoVer, SwHide);
                    SetWindowTextW(_rotulo, TextoPara(controlando: false));
                }
                return 0;

            case WmCommand when (wParam & 0xFFFF) == IdBotao:
                if (Interlocked.Exchange(ref _encerrada, 1) == 0)
                {
                    EnableWindow(lParam, false);
                    _aoEncerrar();
                }
                return 0;

            case WmCtlColorStatic:
                SetTextColor(wParam, CorTexto);
                SetBkColor(wParam, CorFundo);
                return _pincel;

            case WmTimer:
                SetWindowPos(janela, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
                return 0;

            case WmClose:
                // Alt+F4 ou "fechar" de outro programa: ignorado. Só o fim da sessão fecha a barra.
                if (_fechando)
                {
                    DestroyWindow(janela);
                }
                return 0;

            case WmDestroy:
                KillTimer(janela, 1);
                PostQuitMessage(0);
                return 0;
        }

        return DefWindowProcW(janela, mensagem, wParam, lParam);
    }

    private void Liberar()
    {
        if (_fonte != 0)
        {
            DeleteObject(_fonte);
            _fonte = 0;
        }
        UnregisterClassW(_classe, GetModuleHandleW(null));
        if (_pincel != 0)
        {
            DeleteObject(_pincel);
            _pincel = 0;
        }
    }

    public void MostrarSemControle()
    {
        if (_janela != 0)
        {
            PostMessageW(_janela, WmSemControle, 0, 0);
        }
    }

    public void Dispose()
    {
        if (_janela != 0 && _thread.IsAlive)
        {
            _fechando = true;
            PostMessageW(_janela, WmClose, 0, 0);
            _thread.Join(TimeSpan.FromSeconds(5));
        }
        _pronta.Dispose();
    }

    private static BarraIndisponivelException Falha(string funcao) =>
        new($"Não foi possível mostrar a barra de acesso remoto ({funcao}: erro {Marshal.GetLastPInvokeError()}).");

    // ---------- Win32 ----------

    private delegate nint WndProc(nint janela, uint mensagem, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct WndClassEx
    {
        public uint Tamanho;
        public uint Estilo;
        public nint Procedimento;
        public int ExtraClasse;
        public int ExtraJanela;
        public nint Instancia;
        public nint Icone;
        public nint Cursor;
        public nint Fundo;
        public nint NomeMenu;
        public nint NomeClasse;
        public nint IconePequeno;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public nint Janela;
        public uint Mensagem;
        public nint WParam;
        public nint LParam;
        public uint Tempo;
        public int X;
        public int Y;
        public uint Privado;
    }

    private const uint WsPopup = 0x8000_0000, WsChild = 0x4000_0000, WsVisible = 0x1000_0000, WsClipChildren = 0x0200_0000,
        WsBorder = 0x0080_0000, WsTabStop = 0x0001_0000;
    private const uint WsExTopmost = 0x8, WsExToolWindow = 0x80, WsExNoActivate = 0x0800_0000;
    private const uint SsLeft = 0x0, SsCenterImage = 0x200, SsEndEllipsis = 0x4000, BsPushButton = 0x0;
    private const uint WmDestroy = 0x2, WmClose = 0x10, WmSetFont = 0x30, WmCommand = 0x111, WmTimer = 0x113, WmCtlColorStatic = 0x138,
        WmSemControle = 0x8001; // WM_APP + 1
    private const int SwHide = 0, SwShowNoActivate = 4, SmCxScreen = 0, IdcSeta = 32512;
    private const uint SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoActivate = 0x10;
    private static readonly nint HwndTopmost = -1;

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial ushort RegisterClassExW(in WndClassEx classe);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterClassW(string classe, nint instancia);

    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(uint exEstilo, string classe, string titulo, uint estilo,
        int x, int y, int largura, int altura, nint pai, nint menu, nint instancia, nint parametro);

    [LibraryImport("user32.dll")]
    private static partial nint DefWindowProcW(nint janela, uint mensagem, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial int GetMessageW(out Msg msg, nint janela, uint minimo, uint maximo);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TranslateMessage(in Msg msg);

    [LibraryImport("user32.dll")]
    private static partial nint DispatchMessageW(in Msg msg);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(nint janela, uint mensagem, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageW(nint janela, uint mensagem, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial void PostQuitMessage(int codigo);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint janela);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint janela, int comando);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UpdateWindow(nint janela);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowTextW(nint janela, string texto);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnableWindow(nint janela, [MarshalAs(UnmanagedType.Bool)] bool habilitar);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint janela, nint depoisDe, int x, int y, int largura, int altura, uint opcoes);

    [LibraryImport("user32.dll")]
    private static partial nuint SetTimer(nint janela, nuint id, uint ms, nint funcao);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool KillTimer(nint janela, nuint id);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int indice);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForSystem();

    [LibraryImport("user32.dll")]
    private static partial nint LoadCursorW(nint instancia, nint cursor);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? modulo);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateSolidBrush(uint cor);

    [LibraryImport("gdi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateFontW(int altura, int largura, int escapamento, int orientacao, int peso, uint italico,
        uint sublinhado, uint riscado, uint conjunto, uint precisaoSaida, uint precisaoRecorte, uint qualidade, uint familia, string face);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint objeto);

    [LibraryImport("gdi32.dll")]
    private static partial uint SetTextColor(nint dc, uint cor);

    [LibraryImport("gdi32.dll")]
    private static partial uint SetBkColor(nint dc, uint cor);
}

/// <summary>O que a barra mostra além dos botões.</summary>
/// <param name="NomeTecnico">Quem está na tela.</param>
/// <param name="NaoAssistido">Acesso sem a pergunta ao usuário (ADR-018): a barra diz isso.</param>
public sealed record OpcoesBarra(string NomeTecnico, bool NaoAssistido = false);
