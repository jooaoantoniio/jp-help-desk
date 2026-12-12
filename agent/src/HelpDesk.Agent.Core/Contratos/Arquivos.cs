namespace HelpDesk.Agent.Core.Contratos;

// Transferência de arquivos (Fase 5, parte 5b — ADR-020). Espelha DTOs/Arquivos no backend.
// Tudo passa pelo canal já autenticado do agente, em blocos, como pedido e resposta com ID (o mesmo modelo da 5a).
// O servidor pede um bloco por vez e só pede o próximo depois de entregá-lo ao navegador: o ritmo é o de quem recebe,
// e nada é guardado no servidor.

/// <summary>Mensagem <c>PedidoArquivo</c>: uma operação de arquivo.</summary>
/// <param name="Operacao">Uma de <see cref="OperacoesArquivo"/>.</param>
/// <param name="Caminho">
/// LISTAR_PASTA: pasta (vazio = unidades do computador); ABRIR_LEITURA: arquivo a baixar; ABRIR_ESCRITA: arquivo a
/// criar (não pode existir).
/// </param>
/// <param name="TransferenciaId">Devolvido pela abertura; usado nas operações seguintes.</param>
/// <param name="Posicao">LER_BLOCO e ESCREVER_BLOCO: os blocos vêm em ordem, sem pular nem repetir.</param>
/// <param name="Dados">ESCREVER_BLOCO: até <see cref="LimitesArquivos.TamanhoBloco"/> bytes.</param>
/// <param name="TamanhoBytes">ABRIR_ESCRITA: tamanho final anunciado (conferido no fim).</param>
/// <param name="Sha256">CONCLUIR_ESCRITA: hash calculado pelo servidor sobre o que ele enviou.</param>
public record PedidoArquivoAgente(
    Guid PedidoId,
    string Operacao,
    string? Caminho = null,
    Guid? TransferenciaId = null,
    long Posicao = 0,
    byte[]? Dados = null,
    long? TamanhoBytes = null,
    string? Sha256 = null);

/// <summary>Item de uma pasta (ou unidade, na raiz).</summary>
/// <param name="TamanhoBytes">null para pastas e unidades.</param>
public record ItemPastaAgente(string Nome, bool Pasta, long? TamanhoBytes, DateTimeOffset? ModificadoEm);

/// <summary>Resposta a <see cref="PedidoArquivoAgente"/> (método <c>ResponderArquivo</c>).</summary>
/// <param name="Erro">Preenchido = a operação não foi feita (motivo em português, para o técnico).</param>
/// <param name="Caminho">Caminho completo de verdade (pasta listada, arquivo aberto ou criado).</param>
/// <param name="Itens">LISTAR_PASTA.</param>
/// <param name="ItensOmitidos">LISTAR_PASTA: quantos itens passaram do limite e não vieram.</param>
/// <param name="TransferenciaId">ABRIR_LEITURA e ABRIR_ESCRITA.</param>
/// <param name="TamanhoBytes">ABRIR_LEITURA: tamanho do arquivo; CONCLUIR_ESCRITA: tamanho gravado.</param>
/// <param name="Dados">LER_BLOCO.</param>
/// <param name="Sha256">Último LER_BLOCO e CONCLUIR_ESCRITA: hash calculado pelo agente (hexadecimal minúsculo).</param>
public record RespostaArquivoAgente(
    Guid PedidoId,
    string? Erro = null,
    string? Caminho = null,
    IReadOnlyList<ItemPastaAgente>? Itens = null,
    int ItensOmitidos = 0,
    Guid? TransferenciaId = null,
    long? TamanhoBytes = null,
    byte[]? Dados = null,
    string? Sha256 = null);

public static class OperacoesArquivo
{
    public const string ListarPasta = "LISTAR_PASTA";
    public const string AbrirLeitura = "ABRIR_LEITURA";
    public const string LerBloco = "LER_BLOCO";
    public const string AbrirEscrita = "ABRIR_ESCRITA";
    public const string EscreverBloco = "ESCREVER_BLOCO";
    public const string ConcluirEscrita = "CONCLUIR_ESCRITA";
    public const string Cancelar = "CANCELAR";

    public static readonly IReadOnlySet<string> Todas =
        new HashSet<string>([ListarPasta, AbrirLeitura, LerBloco, AbrirEscrita, EscreverBloco, ConcluirEscrita, Cancelar]);
}

/// <summary>Limites (os mesmos do servidor: JpHelpDesk.Api.Models.LimitesArquivos).</summary>
public static class LimitesArquivos
{
    /// <summary>100 MB por arquivo, nos dois sentidos.</summary>
    public const long MaximoBytes = 100L * 1024 * 1024;

    /// <summary>256 KB por bloco: em JSON (base64) fica abaixo do limite de 512 KB do hub.</summary>
    public const int TamanhoBloco = 256 * 1024;

    public const int MaximoItensPasta = 2000;
    public const int MaximoCaracteresCaminho = 1024;
    public const int MaximoCaracteresNome = 255;

    /// <summary>Transferências abertas ao mesmo tempo neste computador.</summary>
    public const int MaximoTransferencias = 2;

    /// <summary>Sem pedido nesse tempo, a transferência é fechada (e o arquivo parcial, apagado).</summary>
    public static readonly TimeSpan Ociosidade = TimeSpan.FromMinutes(2);
}
