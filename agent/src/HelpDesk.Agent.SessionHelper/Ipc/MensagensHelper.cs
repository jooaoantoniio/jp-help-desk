using System.Buffers.Binary;
using System.Text.Json;

namespace HelpDesk.Agent.SessionHelper.Ipc;

/// <summary>Monitor visto pelo helper (coordenadas da área de trabalho virtual).</summary>
public sealed record MonitorSessao(int Indice, string Nome, int X, int Y, int Largura, int Altura, bool Principal);

/// <summary>Conteúdo de <see cref="TipoMensagem.Ola"/>.</summary>
public sealed record OlaHelper(int ProcessoId, int SessaoId, IReadOnlyList<MonitorSessao> Monitores);

/// <summary>Conteúdo de <see cref="TipoMensagem.Iniciar"/>.</summary>
/// <param name="NomeTecnico">
/// Quem está vendo a tela: aparece na barra visível durante toda a transmissão. Obrigatório — sem nome, sem barra,
/// sem transmissão (não existe acesso oculto, ADR-015).
/// </param>
/// <param name="Controle">
/// O usuário permitiu mouse e teclado (o pedido dizia "ver e controlar"). Sem isso, eventos de entrada são ignorados
/// e a barra diz "está vendo"; com isso, diz "está controlando" e ganha o botão "Só ver" (ADR-017).
/// </param>
/// <param name="NaoAssistido">
/// Acesso sem a pergunta ao usuário (trava local + permissão do técnico, ADR-018): a barra diz "não assistido" para
/// quem estiver na tela saber que ninguém pediu licença a ele.
/// </param>
public sealed record ParametrosTransmissao(int Monitor, int LarguraMaxima, int QuadrosPorSegundo, int TaxaKbps, string NomeTecnico,
    bool Controle = false, bool NaoAssistido = false)
{
    public const int LarguraMaximaPadrao = 1920;
    public const int QuadrosPorSegundoPadrao = 15;
    public const int TaxaKbpsPadrao = 2500;
    public const int MaximoCaracteresNome = 100;

    public static ParametrosTransmissao Padrao(string nomeTecnico, bool controle = false, bool naoAssistido = false) =>
        new(0, LarguraMaximaPadrao, QuadrosPorSegundoPadrao, TaxaKbpsPadrao, nomeTecnico, controle, naoAssistido);

    /// <summary>Limites aceitos pelo helper (o serviço não deve pedir fora disso; se pedir, é recusado).</summary>
    public string? Validar() =>
        Monitor < 0 ? "Monitor inválido."
        : LarguraMaxima is < 320 or > 3840 ? "Largura máxima deve estar entre 320 e 3840."
        : QuadrosPorSegundo is < 1 or > 30 ? "Quadros por segundo deve estar entre 1 e 30."
        : TaxaKbps is < 100 or > 20_000 ? "Taxa deve estar entre 100 e 20000 kbps."
        : string.IsNullOrWhiteSpace(NomeTecnico) || NomeTecnico.Length > MaximoCaracteresNome
            ? $"O nome do técnico é obrigatório (até {MaximoCaracteresNome} caracteres)."
        : null;
}

/// <summary>Quadro de vídeo: [horário em 100 ns: 8 bytes LE][chave: 1 byte][H.264 Annex B].</summary>
public readonly record struct QuadroVideo(long Horario100ns, bool Chave, ReadOnlyMemory<byte> AnnexB)
{
    private const int Cabecalho = 9;

    public byte[] Serializar()
    {
        var bytes = new byte[Cabecalho + AnnexB.Length];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, Horario100ns);
        bytes[8] = Chave ? (byte)1 : (byte)0;
        AnnexB.Span.CopyTo(bytes.AsSpan(Cabecalho));
        return bytes;
    }

    public static QuadroVideo Ler(byte[] conteudo)
    {
        if (conteudo.Length < Cabecalho)
        {
            throw new InvalidDataException("Quadro de vídeo sem cabeçalho.");
        }
        return new QuadroVideo(BinaryPrimitives.ReadInt64LittleEndian(conteudo), conteudo[8] == 1, conteudo.AsMemory(Cabecalho));
    }
}

/// <summary>JSON das mensagens de controle (camelCase, como o resto do agente).</summary>
public static class JsonHelper
{
    private static readonly JsonSerializerOptions Opcoes = new(JsonSerializerDefaults.Web);

    public static byte[] Serializar<T>(T valor) => JsonSerializer.SerializeToUtf8Bytes(valor, Opcoes);

    public static T Ler<T>(byte[] conteudo) =>
        JsonSerializer.Deserialize<T>(conteudo, Opcoes) ?? throw new InvalidDataException($"Conteúdo vazio para {typeof(T).Name}.");
}
