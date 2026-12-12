using System.ComponentModel.DataAnnotations;
using JpHelpDesk.Api.Models;

namespace JpHelpDesk.Api.DTOs.Arquivos;

// Transferência de arquivos (Remote Management, Fase 5, parte 5b — ADR-020).
// Espelha HelpDesk.Agent.Core.Contratos.Arquivos no agente.

/// <summary>Item de uma pasta do computador (ou unidade, na raiz).</summary>
/// <param name="Nome">Nome do arquivo ou da pasta (na raiz: C:\, D:\...).</param>
/// <param name="Pasta">true = pasta ou unidade.</param>
/// <param name="TamanhoBytes">Tamanho do arquivo; null para pastas.</param>
/// <param name="ModificadoEm">Última alteração (UTC).</param>
public record ItemPasta(string Nome, bool Pasta, long? TamanhoBytes, DateTimeOffset? ModificadoEm);

/// <summary>Conteúdo de uma pasta, lido agora do computador.</summary>
/// <param name="Caminho">Caminho completo de verdade; vazio = lista das unidades.</param>
/// <param name="Itens">Pastas primeiro, depois arquivos, em ordem alfabética.</param>
/// <param name="ItensOmitidos">Itens além do limite de 2000 que não vieram.</param>
public record PastaResponse(string Caminho, IReadOnlyList<ItemPasta> Itens, int ItensOmitidos);

/// <summary>Baixar um arquivo do computador (POST /api/dispositivos/{id}/arquivos/download).</summary>
public class BaixarArquivoRequest
{
    /// <example>C:\Users\maria\Documents\relatorio.xlsx</example>
    [Required(ErrorMessage = "O caminho do arquivo é obrigatório.")]
    [StringLength(LimitesArquivos.MaximoCaracteresCaminho, ErrorMessage = "O caminho deve ter no máximo 1024 caracteres.")]
    public string Caminho { get; set; } = string.Empty;

    /// <example>Usuário pediu a planilha que não abre para análise.</example>
    [Required(ErrorMessage = "O motivo é obrigatório.")]
    [StringLength(500, MinimumLength = 5, ErrorMessage = "O motivo deve ter entre 5 e 500 caracteres.")]
    public string Motivo { get; set; } = string.Empty;
}

/// <summary>Arquivo gravado no computador.</summary>
/// <param name="Caminho">Caminho completo do arquivo criado.</param>
/// <param name="TamanhoBytes">Bytes gravados.</param>
/// <param name="Sha256">Hash conferido pelo servidor e pelo agente (hexadecimal).</param>
public record ArquivoEnviadoResponse(string Caminho, long TamanhoBytes, string Sha256);

// ---------- Mensagens do agente (hub) ----------

/// <summary>Operações (as mesmas do agente: OperacoesArquivo).</summary>
public static class OperacoesArquivo
{
    public const string ListarPasta = "LISTAR_PASTA";
    public const string AbrirLeitura = "ABRIR_LEITURA";
    public const string LerBloco = "LER_BLOCO";
    public const string AbrirEscrita = "ABRIR_ESCRITA";
    public const string EscreverBloco = "ESCREVER_BLOCO";
    public const string ConcluirEscrita = "CONCLUIR_ESCRITA";
    public const string Cancelar = "CANCELAR";
}

/// <summary>Pedido enviado ao agente (mensagem PedidoArquivo).</summary>
public record PedidoArquivoParaAgente(
    Guid PedidoId,
    string Operacao,
    string? Caminho = null,
    Guid? TransferenciaId = null,
    long Posicao = 0,
    byte[]? Dados = null,
    long? TamanhoBytes = null,
    string? Sha256 = null);

/// <summary>Resposta do agente a um pedido de arquivo (método ResponderArquivo).</summary>
public class RespostaArquivoAgente : IValidatableObject
{
    public Guid PedidoId { get; set; }

    /// <summary>Preenchido = a operação não foi feita (motivo para o técnico).</summary>
    [StringLength(2000)]
    public string? Erro { get; set; }

    [StringLength(LimitesArquivos.MaximoCaracteresCaminho + 16)]
    public string? Caminho { get; set; }

    public List<ItemPasta>? Itens { get; set; }

    [Range(0, int.MaxValue)]
    public int ItensOmitidos { get; set; }

    public Guid? TransferenciaId { get; set; }

    [Range(0, LimitesArquivos.MaximoBytes)]
    public long? TamanhoBytes { get; set; }

    public byte[]? Dados { get; set; }

    [RegularExpression("^[0-9a-fA-F]{64}$")]
    public string? Sha256 { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Itens is { Count: > LimitesArquivos.MaximoItensPasta })
        {
            yield return new ValidationResult($"No máximo {LimitesArquivos.MaximoItensPasta} itens por pasta.");
        }

        if (Itens?.Any(i => string.IsNullOrEmpty(i.Nome) || i.Nome.Length > LimitesArquivos.MaximoCaracteresNome || i.TamanhoBytes < 0) == true)
        {
            yield return new ValidationResult("Item de pasta com dados inválidos.");
        }

        if (Dados is { Length: > LimitesArquivos.TamanhoBloco })
        {
            yield return new ValidationResult("Bloco maior que o permitido.");
        }
    }
}
