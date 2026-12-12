using System.Buffers.Binary;

namespace HelpDesk.Agent.SessionHelper.Ipc;

/// <summary>Tipos de evento de entrada (mouse e teclado) do técnico.</summary>
public enum TipoEntrada : byte
{
    /// <summary>Mover o ponteiro para (X, Y).</summary>
    Mover = 1,
    /// <summary>Apertar ou soltar um botão do mouse em (X, Y).</summary>
    Botao = 2,
    /// <summary>Girar a roda do mouse (Valor = delta, positivo = para cima/direita).</summary>
    Roda = 3,
    /// <summary>Apertar ou soltar uma tecla (Valor = scancode do teclado PC, +0xE000 nas teclas estendidas).</summary>
    Tecla = 4,
    /// <summary>Soltar tudo o que estiver pressionado (o técnico saiu da janela, perdeu o foco ou parou de controlar).</summary>
    SoltarTudo = 5,
    /// <summary>
    /// Ctrl+Alt+Del. <b>Só no serviço</b> (SendSAS, ADR-018): nunca vai ao helper, que o recusa como inválido.
    /// </summary>
    CtrlAltDel = 6,
}

/// <summary>Botões do mouse aceitos.</summary>
public enum BotaoMouse : byte
{
    Esquerdo = 0,
    Meio = 1,
    Direito = 2,
}

/// <summary>
/// Evento de entrada já validado pelo serviço, em 8 bytes: [tipo][botão/horizontal][pressionado][reservado]
/// [X ou valor: 2 bytes LE][Y: 2 bytes LE]. X e Y vão de 0 a 65535 sobre o monitor transmitido (independem da
/// resolução do vídeo que o técnico vê). O helper confere tudo de novo ao ler: um serviço com defeito não injeta
/// nada fora do formato.
/// </summary>
/// <param name="Detalhe">Botão (<see cref="BotaoMouse"/>) em <see cref="TipoEntrada.Botao"/>; 1 = horizontal em <see cref="TipoEntrada.Roda"/>.</param>
/// <param name="Valor">X em Mover/Botão; delta em Roda (com sinal); scancode em Tecla.</param>
public readonly record struct EventoEntrada(TipoEntrada Tipo, byte Detalhe, bool Pressionado, ushort Valor, ushort Y)
{
    public const int Tamanho = 8;

    /// <summary>Delta máximo de roda por evento (10 "cliques" de 120).</summary>
    public const short RodaMaxima = 1200;

    public static EventoEntrada Mover(ushort x, ushort y) => new(TipoEntrada.Mover, 0, false, x, y);

    public static EventoEntrada Botao(BotaoMouse botao, bool pressionado, ushort x, ushort y) =>
        new(TipoEntrada.Botao, (byte)botao, pressionado, x, y);

    public static EventoEntrada Roda(short delta, bool horizontal) =>
        new(TipoEntrada.Roda, horizontal ? (byte)1 : (byte)0, false, unchecked((ushort)delta), 0);

    public static EventoEntrada Tecla(ushort scancode, bool pressionada) => new(TipoEntrada.Tecla, 0, pressionada, scancode, 0);

    public static EventoEntrada SoltarTudo() => new(TipoEntrada.SoltarTudo, 0, false, 0, 0);

    public static EventoEntrada CtrlAltDel() => new(TipoEntrada.CtrlAltDel, 0, false, 0, 0);

    /// <summary>Delta da roda (com sinal).</summary>
    public short Delta => unchecked((short)Valor);

    public byte[] Serializar()
    {
        var bytes = new byte[Tamanho];
        bytes[0] = (byte)Tipo;
        bytes[1] = Detalhe;
        bytes[2] = Pressionado ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), Valor);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), Y);
        return bytes;
    }

    /// <exception cref="InvalidDataException">Tamanho, tipo, botão ou valor fora do formato.</exception>
    public static EventoEntrada Ler(ReadOnlySpan<byte> conteudo)
    {
        if (conteudo.Length != Tamanho)
        {
            throw new InvalidDataException($"Evento de entrada com {conteudo.Length} bytes (esperado {Tamanho}).");
        }

        var evento = new EventoEntrada((TipoEntrada)conteudo[0], conteudo[1], conteudo[2] == 1,
            BinaryPrimitives.ReadUInt16LittleEndian(conteudo[4..]), BinaryPrimitives.ReadUInt16LittleEndian(conteudo[6..]));
        var valido = conteudo[2] <= 1 && conteudo[3] == 0 && evento.Tipo switch
        {
            TipoEntrada.Mover or TipoEntrada.SoltarTudo => evento.Detalhe == 0,
            TipoEntrada.Botao => Enum.IsDefined((BotaoMouse)evento.Detalhe),
            TipoEntrada.Roda => evento.Detalhe <= 1 && evento.Delta != 0 && Math.Abs((int)evento.Delta) <= RodaMaxima,
            TipoEntrada.Tecla => evento.Detalhe == 0 && Teclado.ScancodeValido(evento.Valor),
            _ => false,
        };
        return valido ? evento : throw new InvalidDataException($"Evento de entrada inválido ({evento.Tipo}).");
    }
}
