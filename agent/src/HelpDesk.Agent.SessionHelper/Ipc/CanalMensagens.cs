using System.Buffers.Binary;

namespace HelpDesk.Agent.SessionHelper.Ipc;

/// <summary>Tipos de mensagem entre o serviço (sessão 0) e o helper (sessão do usuário).</summary>
public enum TipoMensagem : byte
{
    // Helper → serviço
    /// <summary>Primeira mensagem do helper: PID, sessão e monitores (JSON).</summary>
    Ola = 1,
    /// <summary>Quadro H.264 (Annex B) com horário e se é quadro-chave. Ver <see cref="QuadroVideo"/>.</summary>
    QuadroVideo = 2,
    /// <summary>Falha no helper (texto UTF-8). O serviço registra no log.</summary>
    Erro = 3,
    /// <summary>O usuário da máquina clicou "Encerrar" na barra: o helper parou de transmitir e vai sair.</summary>
    EncerradoPeloUsuario = 4,
    /// <summary>O usuário clicou "Só ver" na barra: o helper parou de aplicar mouse e teclado (soltou o que estava pressionado).</summary>
    ControleRetirado = 5,

    // Serviço → helper
    /// <summary>Começar a transmitir com os parâmetros dados (JSON, <see cref="ParametrosTransmissao"/>).</summary>
    Iniciar = 10,
    /// <summary>Mandar um quadro-chave no próximo quadro (quem entrou agora precisa dele para decodificar).</summary>
    PedirQuadroChave = 11,
    /// <summary>Encerrar o helper.</summary>
    Parar = 12,
    /// <summary>Evento de mouse ou teclado do técnico (<see cref="EventoEntrada"/>, 8 bytes). Ignorado sem controle.</summary>
    Entrada = 13,
}

/// <summary>Mensagem recebida: tipo e conteúdo.</summary>
public readonly record struct Mensagem(TipoMensagem Tipo, byte[] Conteudo);

/// <summary>
/// Mensagens com tamanho sobre um fluxo (Named Pipe): [tipo: 1 byte][tamanho: 4 bytes LE][conteúdo].
/// O tamanho é limitado na leitura: um lado com defeito não consegue fazer o outro alocar memória sem limite.
/// Envio seguro para várias threads; leitura de uma thread só.
/// </summary>
public sealed class CanalMensagens(Stream fluxo, int tamanhoMaximo = CanalMensagens.TamanhoMaximoPadrao) : IAsyncDisposable
{
    /// <summary>8 MiB: um quadro-chave 4K de alta qualidade fica bem abaixo disso.</summary>
    public const int TamanhoMaximoPadrao = 8 * 1024 * 1024;
    private const int TamanhoCabecalho = 5;

    private readonly SemaphoreSlim _envio = new(1, 1);

    public async Task EnviarAsync(TipoMensagem tipo, ReadOnlyMemory<byte> conteudo, CancellationToken ct = default)
    {
        if (conteudo.Length > tamanhoMaximo)
        {
            throw new ArgumentException($"Mensagem de {conteudo.Length} bytes passa do limite de {tamanhoMaximo}.", nameof(conteudo));
        }

        var cabecalho = new byte[TamanhoCabecalho];
        cabecalho[0] = (byte)tipo;
        BinaryPrimitives.WriteInt32LittleEndian(cabecalho.AsSpan(1), conteudo.Length);

        await _envio.WaitAsync(ct);
        try
        {
            await fluxo.WriteAsync(cabecalho, ct);
            if (!conteudo.IsEmpty)
            {
                await fluxo.WriteAsync(conteudo, ct);
            }
            await fluxo.FlushAsync(ct);
        }
        finally
        {
            _envio.Release();
        }
    }

    /// <summary>Lê a próxima mensagem; <c>null</c> quando o outro lado fechou o canal.</summary>
    public async Task<Mensagem?> ReceberAsync(CancellationToken ct = default)
    {
        var cabecalho = new byte[TamanhoCabecalho];
        if (!await LerTudoAsync(cabecalho, ct))
        {
            return null;
        }

        var tamanho = BinaryPrimitives.ReadInt32LittleEndian(cabecalho.AsSpan(1));
        if (tamanho < 0 || tamanho > tamanhoMaximo)
        {
            throw new InvalidDataException($"Mensagem com tamanho inválido ({tamanho} bytes; limite {tamanhoMaximo}).");
        }
        if (!Enum.IsDefined((TipoMensagem)cabecalho[0]))
        {
            throw new InvalidDataException($"Tipo de mensagem desconhecido: {cabecalho[0]}.");
        }

        var conteudo = new byte[tamanho];
        if (tamanho > 0 && !await LerTudoAsync(conteudo, ct))
        {
            throw new EndOfStreamException("O canal fechou no meio de uma mensagem.");
        }

        return new Mensagem((TipoMensagem)cabecalho[0], conteudo);
    }

    private async Task<bool> LerTudoAsync(Memory<byte> destino, CancellationToken ct)
    {
        var lidos = 0;
        while (lidos < destino.Length)
        {
            var n = await fluxo.ReadAsync(destino[lidos..], ct);
            if (n == 0)
            {
                if (lidos == 0)
                {
                    return false;
                }
                throw new EndOfStreamException("O canal fechou no meio de uma mensagem.");
            }
            lidos += n;
        }
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        await fluxo.DisposeAsync();
        _envio.Dispose();
    }
}
