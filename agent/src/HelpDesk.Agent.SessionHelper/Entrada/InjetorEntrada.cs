using System.Runtime.InteropServices;
using HelpDesk.Agent.SessionHelper.Captura;
using HelpDesk.Agent.SessionHelper.Ipc;

namespace HelpDesk.Agent.SessionHelper.Entrada;

/// <summary>Aplica mouse e teclado do técnico na sessão do usuário (abstração para testar o helper sem mexer no mouse).</summary>
public interface IInjetorEntrada : IDisposable
{
    /// <returns><c>false</c> se o Windows recusou (ex.: janela de administrador na frente e o helper sem privilégio).</returns>
    bool Aplicar(EventoEntrada evento);

    /// <summary>Solta teclas e botões que ainda estejam pressionados — nada fica "preso" quando o controle acaba.</summary>
    void SoltarTudo();
}

/// <summary>
/// <c>SendInput</c> do Windows. Teclas vão por scancode (o layout da máquina decide o caractere); o mouse vai em
/// coordenadas absolutas da área de trabalho virtual, calculadas a partir do monitor transmitido. Só funciona dentro
/// da sessão e da área de trabalho que está na tela — por isso fica no helper, nunca no serviço. Como SYSTEM (serviço
/// instalado), alcança também janelas de administrador, a tela de login e o UAC (o UIPI não bloqueia SYSTEM).
/// </summary>
public sealed partial class InjetorEntrada(MonitorSessao monitor) : IInjetorEntrada
{
    private readonly Lock _trava = new();
    private readonly HashSet<ushort> _teclas = [];
    private readonly HashSet<BotaoMouse> _botoes = [];

    public bool Aplicar(EventoEntrada evento)
    {
        lock (_trava)
        {
            switch (evento.Tipo)
            {
                case TipoEntrada.Mover:
                    return Enviar(Mouse(evento.Valor, evento.Y, 0, 0));

                case TipoEntrada.Botao:
                    var botao = (BotaoMouse)evento.Detalhe;
                    if (evento.Pressionado ? !_botoes.Add(botao) : !_botoes.Remove(botao))
                    {
                        return true; // repetido (ex.: soltar o que já foi solto ao perder o foco)
                    }
                    return Enviar(Mouse(evento.Valor, evento.Y, FlagBotao(botao, evento.Pressionado), 0));

                case TipoEntrada.Roda:
                    return Enviar(new Input
                    {
                        Tipo = InputMouse,
                        Uniao = new UniaoInput
                        {
                            Mouse = new MouseInput
                            {
                                Dados = unchecked((uint)(int)evento.Delta),
                                Flags = evento.Detalhe == 1 ? MouseHRoda : MouseRoda
                            }
                        }
                    });

                case TipoEntrada.Tecla:
                    if (evento.Pressionado)
                    {
                        _teclas.Add(evento.Valor); // repetição automática do navegador chega como vários "pressionado"
                    }
                    else if (!_teclas.Remove(evento.Valor))
                    {
                        return true;
                    }
                    return Enviar(Tecla(evento.Valor, evento.Pressionado));

                case TipoEntrada.SoltarTudo:
                    SoltarTudoSemTrava();
                    return true;

                default:
                    return false;
            }
        }
    }

    public void SoltarTudo()
    {
        lock (_trava)
        {
            SoltarTudoSemTrava();
        }
    }

    private void SoltarTudoSemTrava()
    {
        foreach (var tecla in _teclas)
        {
            Enviar(Tecla(tecla, pressionada: false));
        }
        foreach (var botao in _botoes)
        {
            Enviar(new Input { Tipo = InputMouse, Uniao = new UniaoInput { Mouse = new MouseInput { Flags = FlagBotao(botao, false) } } });
        }
        _teclas.Clear();
        _botoes.Clear();
    }

    public void Dispose() => SoltarTudo();

    /// <summary>
    /// (0–65535 sobre o monitor transmitido) → coordenada absoluta do SendInput (0–65535 sobre a área de trabalho
    /// virtual, que junta todos os monitores). Tudo em pixels físicos.
    /// </summary>
    internal static (int Dx, int Dy) Absoluto(ushort x, ushort y, MonitorSessao monitor, (int X, int Y, int Largura, int Altura) virtual_)
    {
        var px = monitor.X + (int)Math.Round(x * (monitor.Largura - 1) / 65535.0);
        var py = monitor.Y + (int)Math.Round(y * (monitor.Altura - 1) / 65535.0);
        var dx = (int)Math.Round((px - virtual_.X) * 65535.0 / Math.Max(1, virtual_.Largura - 1));
        var dy = (int)Math.Round((py - virtual_.Y) * 65535.0 / Math.Max(1, virtual_.Altura - 1));
        return (Math.Clamp(dx, 0, 65535), Math.Clamp(dy, 0, 65535));
    }

    private Input Mouse(ushort x, ushort y, uint botao, uint dados)
    {
        CapturaTela.GarantirPixelsFisicos();
        var areaVirtual = (GetSystemMetrics(SmXVirtual), GetSystemMetrics(SmYVirtual), GetSystemMetrics(SmCxVirtual), GetSystemMetrics(SmCyVirtual));
        var (dx, dy) = Absoluto(x, y, monitor, areaVirtual);
        return new Input
        {
            Tipo = InputMouse,
            Uniao = new UniaoInput
            {
                Mouse = new MouseInput { Dx = dx, Dy = dy, Dados = dados, Flags = MouseMover | MouseAbsoluto | MouseAreaVirtual | botao }
            }
        };
    }

    private static Input Tecla(ushort scancode, bool pressionada) => new()
    {
        Tipo = InputTeclado,
        Uniao = new UniaoInput
        {
            Teclado = new KeybdInput
            {
                Scan = (ushort)(scancode & 0xFF),
                Flags = TeclaScancode
                    | ((scancode & Teclado.Estendida) == Teclado.Estendida ? TeclaEstendida : 0)
                    | (pressionada ? 0 : TeclaSolta)
            }
        }
    };

    private static uint FlagBotao(BotaoMouse botao, bool pressionado) => botao switch
    {
        BotaoMouse.Esquerdo => pressionado ? 0x0002u : 0x0004u,
        BotaoMouse.Direito => pressionado ? 0x0008u : 0x0010u,
        _ => pressionado ? 0x0020u : 0x0040u,
    };

    private static bool Enviar(Input input)
    {
        // Na área de trabalho que está na tela (como SYSTEM, inclusive tela de login e UAC).
        AreaTrabalhoEntrada.Seguir();
        return SendInput(1, [input], Marshal.SizeOf<Input>()) == 1;
    }

    // ---------- Win32 ----------

    private const uint InputMouse = 0, InputTeclado = 1;
    private const uint MouseMover = 0x0001, MouseRoda = 0x0800, MouseHRoda = 0x1000, MouseAreaVirtual = 0x4000, MouseAbsoluto = 0x8000;
    private const uint TeclaEstendida = 0x0001, TeclaSolta = 0x0002, TeclaScancode = 0x0008;
    private const int SmXVirtual = 76, SmYVirtual = 77, SmCxVirtual = 78, SmCyVirtual = 79;

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint Dados;
        public uint Flags;
        public uint Tempo;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeybdInput
    {
        public ushort Vk;
        public ushort Scan;
        public uint Flags;
        public uint Tempo;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct UniaoInput
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeybdInput Teclado;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Tipo;
        public UniaoInput Uniao;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint SendInput(uint quantidade, [In] Input[] entradas, int tamanho);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int indice);
}
