using System.Text.Json;
using HelpDesk.Agent.SessionHelper.Ipc;

namespace HelpDesk.Agent.RemoteAccess;

/// <summary>
/// Mensagens de mouse e teclado do navegador (canal de dados WebRTC "entrada", JSON pequeno) → <see cref="EventoEntrada"/>.
/// Tudo é conferido aqui; o que não estiver exatamente no formato é descartado (<c>null</c>):
/// <list type="bullet">
/// <item><c>{"t":"m","x":0.5,"y":0.25}</c> — mover (x e y de 0 a 1 sobre a imagem);</item>
/// <item><c>{"t":"b","b":0,"d":true,"x":..,"y":..}</c> — botão 0/1/2 (esquerdo/meio/direito) apertado (d) ou solto;</item>
/// <item><c>{"t":"w","d":120,"h":false}</c> — roda (positivo = para cima/direita, até ±1200);</item>
/// <item><c>{"t":"k","c":"KeyA","d":true}</c> — tecla física (KeyboardEvent.code) apertada ou solta;</item>
/// <item><c>{"t":"r"}</c> — soltar tudo;</item>
/// <item><c>{"t":"cad"}</c> — Ctrl+Alt+Del (o serviço decide se pode: trava do não assistido e política do Windows).</item>
/// </list>
/// </summary>
public static class ProtocoloEntrada
{
    /// <summary>Maior mensagem aceita (as válidas têm menos de 60 caracteres).</summary>
    public const int TamanhoMaximo = 256;

    public static EventoEntrada? Ler(string mensagem)
    {
        if (mensagem.Length is 0 or > TamanhoMaximo)
        {
            return null;
        }

        try
        {
            using var json = JsonDocument.Parse(mensagem);
            var r = json.RootElement;
            if (r.ValueKind != JsonValueKind.Object || !Texto(r, "t", out var tipo))
            {
                return null;
            }

            return tipo switch
            {
                "m" when Coordenadas(r, out var x, out var y) => EventoEntrada.Mover(x, y),
                "b" when Inteiro(r, "b", out var b) && b is >= 0 and <= 2 && Logico(r, "d", out var d) && Coordenadas(r, out var x, out var y)
                    => EventoEntrada.Botao((BotaoMouse)b, d, x, y),
                "w" when Inteiro(r, "d", out var delta) && delta != 0 && Math.Abs(delta) <= EventoEntrada.RodaMaxima && Logico(r, "h", out var h)
                    => EventoEntrada.Roda((short)delta, h),
                "k" when Texto(r, "c", out var codigo) && Teclado.Scancode(codigo) is { } scancode && Logico(r, "d", out var d)
                    => EventoEntrada.Tecla(scancode, d),
                "r" => EventoEntrada.SoltarTudo(),
                "cad" => EventoEntrada.CtrlAltDel(),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>0–1 sobre a imagem → 0–65535 sobre o monitor.</summary>
    private static bool Coordenadas(JsonElement r, out ushort x, out ushort y)
    {
        x = y = 0;
        if (!Fracao(r, "x", out var fx) || !Fracao(r, "y", out var fy))
        {
            return false;
        }
        x = (ushort)Math.Round(fx * 65535);
        y = (ushort)Math.Round(fy * 65535);
        return true;
    }

    private static bool Fracao(JsonElement r, string nome, out double valor)
    {
        valor = 0;
        return r.TryGetProperty(nome, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out valor)
            && double.IsFinite(valor) && valor is >= 0 and <= 1;
    }

    private static bool Inteiro(JsonElement r, string nome, out int valor)
    {
        valor = 0;
        return r.TryGetProperty(nome, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out valor);
    }

    private static bool Logico(JsonElement r, string nome, out bool valor)
    {
        valor = false;
        if (!r.TryGetProperty(nome, out var p) || p.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return false;
        }
        valor = p.GetBoolean();
        return true;
    }

    private static bool Texto(JsonElement r, string nome, out string valor)
    {
        valor = string.Empty;
        if (!r.TryGetProperty(nome, out var p) || p.ValueKind != JsonValueKind.String)
        {
            return false;
        }
        valor = p.GetString()!;
        return true;
    }
}

/// <summary>
/// Limite de eventos por segundo (balde de fichas). Movimento de mouse a 60 Hz mais digitação rápida fica bem
/// abaixo; um navegador com defeito (ou adulterado) não inunda o helper.
/// </summary>
public sealed class LimiteEventos(TimeProvider tempo, int porSegundo = LimiteEventos.PadraoPorSegundo)
{
    public const int PadraoPorSegundo = 250;

    private readonly Lock _trava = new();
    private double _fichas = porSegundo;
    private long _ultimo = tempo.GetTimestamp();

    public bool Permitir()
    {
        lock (_trava)
        {
            var agora = tempo.GetTimestamp();
            _fichas = Math.Min(porSegundo, _fichas + tempo.GetElapsedTime(_ultimo, agora).TotalSeconds * porSegundo);
            _ultimo = agora;
            if (_fichas < 1)
            {
                return false;
            }
            _fichas--;
            return true;
        }
    }
}
