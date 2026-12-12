using System.Collections.Frozen;

namespace HelpDesk.Agent.SessionHelper.Ipc;

/// <summary>
/// Teclas físicas aceitas: <c>KeyboardEvent.code</c> do navegador → scancode do teclado PC (conjunto 1; +0xE000 nas
/// teclas estendidas). É a posição da tecla, não o caractere: quem traduz em letra é o layout da máquina remota
/// (ABNT2, US...), como se o técnico estivesse no teclado dela. Lista fechada: código desconhecido é ignorado.
/// </summary>
/// <remarks>
/// Ctrl+Alt+Del não existe aqui: o Windows não aceita essa combinação vinda de programas (área de trabalho segura é a
/// parte 4). Pause/Break fica de fora (sequência E1 que o SendInput não reproduz).
/// </remarks>
public static class Teclado
{
    public const ushort Estendida = 0xE000;

    private static readonly FrozenDictionary<string, ushort> Codigos = new Dictionary<string, ushort>
    {
        // Letras (posição QWERTY)
        ["KeyQ"] = 0x10, ["KeyW"] = 0x11, ["KeyE"] = 0x12, ["KeyR"] = 0x13, ["KeyT"] = 0x14, ["KeyY"] = 0x15,
        ["KeyU"] = 0x16, ["KeyI"] = 0x17, ["KeyO"] = 0x18, ["KeyP"] = 0x19, ["KeyA"] = 0x1E, ["KeyS"] = 0x1F,
        ["KeyD"] = 0x20, ["KeyF"] = 0x21, ["KeyG"] = 0x22, ["KeyH"] = 0x23, ["KeyJ"] = 0x24, ["KeyK"] = 0x25,
        ["KeyL"] = 0x26, ["KeyZ"] = 0x2C, ["KeyX"] = 0x2D, ["KeyC"] = 0x2E, ["KeyV"] = 0x2F, ["KeyB"] = 0x30,
        ["KeyN"] = 0x31, ["KeyM"] = 0x32,
        // Números e símbolos da linha de cima e do meio
        ["Digit1"] = 0x02, ["Digit2"] = 0x03, ["Digit3"] = 0x04, ["Digit4"] = 0x05, ["Digit5"] = 0x06,
        ["Digit6"] = 0x07, ["Digit7"] = 0x08, ["Digit8"] = 0x09, ["Digit9"] = 0x0A, ["Digit0"] = 0x0B,
        ["Minus"] = 0x0C, ["Equal"] = 0x0D, ["BracketLeft"] = 0x1A, ["BracketRight"] = 0x1B, ["Backslash"] = 0x2B,
        ["Semicolon"] = 0x27, ["Quote"] = 0x28, ["Backquote"] = 0x29, ["Comma"] = 0x33, ["Period"] = 0x34,
        ["Slash"] = 0x35,
        // Teclas extras de layouts internacionais (ABNT2: "\|" ao lado do Shift esquerdo e "/?" ao lado do direito)
        ["IntlBackslash"] = 0x56, ["IntlRo"] = 0x73, ["IntlYen"] = 0x7D,
        // Controle
        ["Escape"] = 0x01, ["Backspace"] = 0x0E, ["Tab"] = 0x0F, ["Enter"] = 0x1C, ["Space"] = 0x39, ["CapsLock"] = 0x3A,
        ["ShiftLeft"] = 0x2A, ["ShiftRight"] = 0x36, ["ControlLeft"] = 0x1D, ["ControlRight"] = Estendida | 0x1D,
        ["AltLeft"] = 0x38, ["AltRight"] = Estendida | 0x38, ["MetaLeft"] = Estendida | 0x5B, ["MetaRight"] = Estendida | 0x5C,
        ["ContextMenu"] = Estendida | 0x5D,
        // Funções
        ["F1"] = 0x3B, ["F2"] = 0x3C, ["F3"] = 0x3D, ["F4"] = 0x3E, ["F5"] = 0x3F, ["F6"] = 0x40, ["F7"] = 0x41,
        ["F8"] = 0x42, ["F9"] = 0x43, ["F10"] = 0x44, ["F11"] = 0x57, ["F12"] = 0x58,
        ["PrintScreen"] = Estendida | 0x37, ["ScrollLock"] = 0x46,
        // Navegação
        ["Insert"] = Estendida | 0x52, ["Delete"] = Estendida | 0x53, ["Home"] = Estendida | 0x47, ["End"] = Estendida | 0x4F,
        ["PageUp"] = Estendida | 0x49, ["PageDown"] = Estendida | 0x51, ["ArrowUp"] = Estendida | 0x48,
        ["ArrowDown"] = Estendida | 0x50, ["ArrowLeft"] = Estendida | 0x4B, ["ArrowRight"] = Estendida | 0x4D,
        // Teclado numérico
        ["NumLock"] = Estendida | 0x45, ["NumpadDivide"] = Estendida | 0x35, ["NumpadMultiply"] = 0x37,
        ["NumpadSubtract"] = 0x4A, ["NumpadAdd"] = 0x4E, ["NumpadEnter"] = Estendida | 0x1C, ["NumpadDecimal"] = 0x53,
        ["NumpadComma"] = 0x7E, ["Numpad0"] = 0x52, ["Numpad1"] = 0x4F, ["Numpad2"] = 0x50, ["Numpad3"] = 0x51,
        ["Numpad4"] = 0x4B, ["Numpad5"] = 0x4C, ["Numpad6"] = 0x4D, ["Numpad7"] = 0x47, ["Numpad8"] = 0x48,
        ["Numpad9"] = 0x49,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenSet<ushort> Validos = Codigos.Values.ToFrozenSet();

    /// <summary>Scancode da tecla física, ou <c>null</c> se o código não é aceito.</summary>
    public static ushort? Scancode(string codigo) => Codigos.TryGetValue(codigo, out var s) ? s : null;

    public static bool ScancodeValido(ushort scancode) => Validos.Contains(scancode);

    public static int Quantidade => Codigos.Count;
}
