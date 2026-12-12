using HelpDesk.Agent.Core.Contratos;

namespace HelpDesk.Agent.Core.Sistema;

/// <summary>Pedido recusado por regra do agente (caminho inválido, pasta protegida, arquivo já existe...).</summary>
public sealed class ArquivoRecusadoException(string mensagem) : Exception(mensagem);

/// <summary>Pasta lida: caminho de verdade, itens (pastas primeiro) e quantos passaram do limite.</summary>
public record PastaLida(string Caminho, IReadOnlyList<ItemPastaAgente> Itens, int Omitidos);

/// <summary>
/// Arquivo aberto para leitura ou um arquivo parcial em gravação. <see cref="CaminhoParcial"/> preenchido = gravação:
/// os bytes vão para um arquivo temporário na mesma pasta, que só vira <see cref="Caminho"/> ao concluir.
/// </summary>
public sealed class ArquivoAberto(Stream fluxo, string caminho, long tamanhoBytes, string? caminhoParcial) : IDisposable
{
    public Stream Fluxo { get; } = fluxo;

    /// <summary>Caminho de verdade do arquivo (na gravação, o nome final).</summary>
    public string Caminho { get; } = caminho;

    /// <summary>Tamanho do arquivo (leitura) ou anunciado (gravação).</summary>
    public long TamanhoBytes { get; } = tamanhoBytes;

    public string? CaminhoParcial { get; } = caminhoParcial;

    public void Dispose() => Fluxo.Dispose();
}

/// <summary>
/// Arquivos do computador (Fase 5, parte 5b — ADR-020). Implementado em HelpDesk.Agent.Management. Regras do agente
/// (pastas protegidas, caminhos de rede, nomes reservados) viram <see cref="ArquivoRecusadoException"/>; erros do
/// Windows chegam como <see cref="IOException"/> ou <see cref="UnauthorizedAccessException"/>.
/// </summary>
public interface IArquivosSistema
{
    /// <summary>Unidades locais prontas (C:\, D:\...). Unidades de rede ficam de fora.</summary>
    IReadOnlyList<ItemPastaAgente> ListarUnidades();

    PastaLida ListarPasta(string caminho, int maximoItens);

    ArquivoAberto AbrirLeitura(string caminho);

    /// <summary>Prepara a gravação de um arquivo novo (recusa se já existir ou se faltar espaço).</summary>
    ArquivoAberto CriarParcial(string caminhoFinal, long tamanhoBytes);

    /// <summary>Grava no disco e dá o nome final ao arquivo parcial (sem sobrescrever). Devolve o caminho final.</summary>
    string Concluir(ArquivoAberto parcial);

    /// <summary>Fecha e apaga o arquivo parcial (gravação desistida ou com erro).</summary>
    void Descartar(ArquivoAberto parcial);
}
