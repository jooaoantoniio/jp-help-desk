using System.Security.Cryptography;
using System.Threading.Channels;
using HelpDesk.Agent.Communication;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Management;
using Microsoft.Extensions.Logging.Abstractions;

namespace HelpDesk.Agent.Tests.Communication;

/// <summary>
/// Orquestração da transferência no agente (ADR-020, parte 5b), com arquivos de verdade numa pasta temporária: trava,
/// blocos em ordem, SHA-256, arquivo parcial, limites e fechamento por ociosidade ou queda da conexão.
/// </summary>
public sealed class TransferenciaArquivosTests : IDisposable
{
    private readonly string _raiz = Directory.CreateTempSubdirectory("jpagent-transf-").FullName;
    private readonly ConfiguracaoEmMemoria _config = new("https://helpdesk.empresa.com/", null);
    private readonly RelogioManual _relogio = new();
    private readonly TransferenciaArquivos _transferencia;

    public TransferenciaArquivosTests()
    {
        _config.Atual = _config.Atual with { TransferenciaArquivos = true };
        _transferencia = new TransferenciaArquivos(new ArquivosWindows([], []), new TravaTransferenciaArquivos(_config), _relogio,
            NullLogger<TransferenciaArquivos>.Instance);
    }

    private RespostaArquivoAgente Pedir(string operacao, string? caminho = null, Guid? transferencia = null, long posicao = 0,
        byte[]? dados = null, long? tamanho = null, string? sha = null, CancellationToken conexao = default) =>
        _transferencia.Processar(new PedidoArquivoAgente(Guid.NewGuid(), operacao, caminho, transferencia, posicao, dados, tamanho, sha), conexao);

    private static string Sha(byte[] dados) => Convert.ToHexStringLower(SHA256.HashData(dados));

    private static byte[] Aleatorios(int tamanho)
    {
        var dados = new byte[tamanho];
        Random.Shared.NextBytes(dados);
        return dados;
    }

    private string[] Parciais() => Directory.GetFiles(_raiz, "*" + ArquivosWindows.SufixoParcial);

    [Fact]
    public void Com_a_trava_bloqueada_nada_e_listado_nem_aberto()
    {
        _config.Atual = _config.Atual with { TransferenciaArquivos = false };
        File.WriteAllText(Path.Combine(_raiz, "a.txt"), "x");

        var lista = Pedir(OperacoesArquivo.ListarPasta, _raiz);
        var leitura = Pedir(OperacoesArquivo.AbrirLeitura, Path.Combine(_raiz, "a.txt"));
        var escrita = Pedir(OperacoesArquivo.AbrirEscrita, Path.Combine(_raiz, "b.txt"), tamanho: 1);

        Assert.All([lista, leitura, escrita], r => Assert.Contains("transferenciaArquivos", r.Erro));
        Assert.Null(lista.Itens);
        Assert.Equal(0, _transferencia.Abertas);
        Assert.False(File.Exists(Path.Combine(_raiz, "b.txt")));
        Assert.Empty(Parciais());
    }

    [Fact]
    public void Sem_caminho_lista_as_unidades_e_com_caminho_a_pasta()
    {
        File.WriteAllText(Path.Combine(_raiz, "a.txt"), "x");

        var unidades = Pedir(OperacoesArquivo.ListarPasta);
        var pasta = Pedir(OperacoesArquivo.ListarPasta, _raiz);

        Assert.Null(unidades.Erro);
        Assert.Contains(unidades.Itens!, u => u.Nome.Equals(Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase));
        Assert.Equal(_raiz, pasta.Caminho, ignoreCase: true);
        Assert.Equal("a.txt", Assert.Single(pasta.Itens!).Nome);
    }

    [Fact]
    public void Download_em_blocos_na_ordem_com_o_sha_do_que_foi_lido()
    {
        var conteudo = Aleatorios(LimitesArquivos.TamanhoBloco * 2 + 1000);
        var caminho = Path.Combine(_raiz, "baixar.bin");
        File.WriteAllBytes(caminho, conteudo);

        var aberto = Pedir(OperacoesArquivo.AbrirLeitura, caminho);
        Assert.Null(aberto.Erro);
        Assert.Equal(conteudo.Length, aberto.TamanhoBytes);
        Assert.Equal(1, _transferencia.Abertas);

        var recebido = new MemoryStream();
        RespostaArquivoAgente bloco;
        do
        {
            bloco = Pedir(OperacoesArquivo.LerBloco, transferencia: aberto.TransferenciaId, posicao: recebido.Length);
            Assert.Null(bloco.Erro);
            Assert.True(bloco.Dados!.Length <= LimitesArquivos.TamanhoBloco);
            recebido.Write(bloco.Dados);
        }
        while (bloco.Sha256 is null);

        Assert.Equal(conteudo, recebido.ToArray());
        Assert.Equal(Sha(conteudo), bloco.Sha256);
        Assert.Equal(0, _transferencia.Abertas);
    }

    [Fact]
    public void Arquivo_vazio_vem_num_bloco_vazio_com_o_sha_de_nada()
    {
        var caminho = Path.Combine(_raiz, "vazio.txt");
        File.WriteAllBytes(caminho, []);

        var aberto = Pedir(OperacoesArquivo.AbrirLeitura, caminho);
        var bloco = Pedir(OperacoesArquivo.LerBloco, transferencia: aberto.TransferenciaId);

        Assert.Empty(bloco.Dados!);
        Assert.Equal(Sha([]), bloco.Sha256);
    }

    [Fact]
    public void Bloco_fora_de_ordem_interrompe_a_transferencia()
    {
        var caminho = Path.Combine(_raiz, "ordem.bin");
        File.WriteAllBytes(caminho, Aleatorios(LimitesArquivos.TamanhoBloco * 2));
        var aberto = Pedir(OperacoesArquivo.AbrirLeitura, caminho);

        var pulou = Pedir(OperacoesArquivo.LerBloco, transferencia: aberto.TransferenciaId, posicao: LimitesArquivos.TamanhoBloco);
        var depois = Pedir(OperacoesArquivo.LerBloco, transferencia: aberto.TransferenciaId, posicao: 0);

        Assert.Contains("fora de ordem", pulou.Erro);
        Assert.Contains("desconhecida", depois.Erro);
        Assert.Equal(0, _transferencia.Abertas);
    }

    [Fact]
    public void Upload_confere_tamanho_e_sha_e_so_entao_cria_o_arquivo()
    {
        var conteudo = Aleatorios(LimitesArquivos.TamanhoBloco + 10);
        var destino = Path.Combine(_raiz, "enviado.bin");

        var aberto = Pedir(OperacoesArquivo.AbrirEscrita, destino, tamanho: conteudo.Length);
        Assert.Null(aberto.Erro);
        Assert.Equal(destino, aberto.Caminho, ignoreCase: true);

        var primeiro = Pedir(OperacoesArquivo.EscreverBloco, transferencia: aberto.TransferenciaId, dados: conteudo[..LimitesArquivos.TamanhoBloco]);
        var segundo = Pedir(OperacoesArquivo.EscreverBloco, transferencia: aberto.TransferenciaId, posicao: LimitesArquivos.TamanhoBloco,
            dados: conteudo[LimitesArquivos.TamanhoBloco..]);
        Assert.Null(primeiro.Erro);
        Assert.Null(segundo.Erro);
        Assert.False(File.Exists(destino));
        Assert.Single(Parciais());

        var concluido = Pedir(OperacoesArquivo.ConcluirEscrita, transferencia: aberto.TransferenciaId, sha: Sha(conteudo));

        Assert.Null(concluido.Erro);
        Assert.Equal(Sha(conteudo), concluido.Sha256);
        Assert.Equal(conteudo.Length, concluido.TamanhoBytes);
        Assert.Equal(conteudo, File.ReadAllBytes(destino));
        Assert.Empty(Parciais());
        Assert.Equal(0, _transferencia.Abertas);
    }

    [Fact]
    public void Upload_com_sha_diferente_nao_grava_nada()
    {
        var conteudo = Aleatorios(100);
        var destino = Path.Combine(_raiz, "corrompido.bin");
        var aberto = Pedir(OperacoesArquivo.AbrirEscrita, destino, tamanho: 100);
        Pedir(OperacoesArquivo.EscreverBloco, transferencia: aberto.TransferenciaId, dados: conteudo);

        var concluido = Pedir(OperacoesArquivo.ConcluirEscrita, transferencia: aberto.TransferenciaId, sha: Sha(Aleatorios(100)));

        Assert.Contains("SHA-256", concluido.Erro);
        Assert.False(File.Exists(destino));
        Assert.Empty(Parciais());
    }

    [Fact]
    public void Upload_com_bytes_a_mais_ou_a_menos_e_desfeito()
    {
        var aMais = Pedir(OperacoesArquivo.AbrirEscrita, Path.Combine(_raiz, "a-mais.bin"), tamanho: 10);
        var excesso = Pedir(OperacoesArquivo.EscreverBloco, transferencia: aMais.TransferenciaId, dados: Aleatorios(11));

        var aMenos = Pedir(OperacoesArquivo.AbrirEscrita, Path.Combine(_raiz, "a-menos.bin"), tamanho: 10);
        Pedir(OperacoesArquivo.EscreverBloco, transferencia: aMenos.TransferenciaId, dados: Aleatorios(5));
        var falta = Pedir(OperacoesArquivo.ConcluirEscrita, transferencia: aMenos.TransferenciaId, sha: "x");

        Assert.Contains("mais bytes", excesso.Erro);
        Assert.Contains("Faltaram", falta.Erro);
        Assert.Empty(Directory.GetFiles(_raiz));
        Assert.Equal(0, _transferencia.Abertas);
    }

    [Fact]
    public void Desligar_a_trava_no_meio_interrompe_e_apaga_o_parcial()
    {
        var aberto = Pedir(OperacoesArquivo.AbrirEscrita, Path.Combine(_raiz, "meio.bin"), tamanho: 20);
        Pedir(OperacoesArquivo.EscreverBloco, transferencia: aberto.TransferenciaId, dados: Aleatorios(10));

        _config.Atual = _config.Atual with { TransferenciaArquivos = false };
        var bloco = Pedir(OperacoesArquivo.EscreverBloco, transferencia: aberto.TransferenciaId, posicao: 10, dados: Aleatorios(10));

        Assert.NotNull(bloco.Erro);
        Assert.Empty(Directory.GetFiles(_raiz));
        Assert.Equal(0, _transferencia.Abertas);
    }

    [Fact]
    public void No_maximo_duas_transferencias_abertas()
    {
        File.WriteAllText(Path.Combine(_raiz, "a.txt"), "a");
        var primeira = Pedir(OperacoesArquivo.AbrirLeitura, Path.Combine(_raiz, "a.txt"));
        var segunda = Pedir(OperacoesArquivo.AbrirEscrita, Path.Combine(_raiz, "b.txt"), tamanho: 1);

        var terceira = Pedir(OperacoesArquivo.AbrirLeitura, Path.Combine(_raiz, "a.txt"));

        Assert.Null(primeira.Erro);
        Assert.Null(segunda.Erro);
        Assert.Contains("transferências demais", terceira.Erro);
    }

    [Fact]
    public void Cancelar_fecha_e_apaga_o_parcial_mesmo_com_a_trava_bloqueada()
    {
        var aberto = Pedir(OperacoesArquivo.AbrirEscrita, Path.Combine(_raiz, "cancelado.bin"), tamanho: 10);
        Pedir(OperacoesArquivo.EscreverBloco, transferencia: aberto.TransferenciaId, dados: Aleatorios(5));
        _config.Atual = _config.Atual with { TransferenciaArquivos = false };

        var cancelado = Pedir(OperacoesArquivo.Cancelar, transferencia: aberto.TransferenciaId);

        Assert.Null(cancelado.Erro);
        Assert.Empty(Directory.GetFiles(_raiz));
        Assert.Equal(0, _transferencia.Abertas);
    }

    [Fact]
    public void Transferencia_parada_por_tempo_demais_e_fechada()
    {
        var aberto = Pedir(OperacoesArquivo.AbrirEscrita, Path.Combine(_raiz, "parado.bin"), tamanho: 10);
        Pedir(OperacoesArquivo.EscreverBloco, transferencia: aberto.TransferenciaId, dados: Aleatorios(5));

        _relogio.Agora += LimitesArquivos.Ociosidade + TimeSpan.FromSeconds(1);
        var depois = Pedir(OperacoesArquivo.EscreverBloco, transferencia: aberto.TransferenciaId, posicao: 5, dados: Aleatorios(5));

        Assert.Contains("desconhecida", depois.Erro);
        Assert.Empty(Directory.GetFiles(_raiz));
    }

    [Fact]
    public void Transferencia_da_conexao_que_caiu_e_fechada()
    {
        using var conexao = new CancellationTokenSource();
        var aberto = Pedir(OperacoesArquivo.AbrirEscrita, Path.Combine(_raiz, "queda.bin"), tamanho: 10, conexao: conexao.Token);

        conexao.Cancel();
        Pedir(OperacoesArquivo.ListarPasta, _raiz);

        Assert.Equal(0, _transferencia.Abertas);
        Assert.Empty(Parciais());
    }

    [Fact]
    public void Operacao_desconhecida_e_transferencia_de_outro_sentido_sao_recusadas()
    {
        File.WriteAllText(Path.Combine(_raiz, "a.txt"), "a");
        var leitura = Pedir(OperacoesArquivo.AbrirLeitura, Path.Combine(_raiz, "a.txt"));

        Assert.Contains("desconhecida", Pedir("APAGAR", Path.Combine(_raiz, "a.txt")).Erro);
        Assert.Contains("desconhecida", Pedir(OperacoesArquivo.EscreverBloco, transferencia: leitura.TransferenciaId, dados: [1]).Erro);
        Assert.True(File.Exists(Path.Combine(_raiz, "a.txt")));
    }

    [Fact]
    public void Erros_do_windows_viram_mensagens_para_o_tecnico()
    {
        Assert.Equal("Arquivo ou pasta não encontrado.", Pedir(OperacoesArquivo.AbrirLeitura, Path.Combine(_raiz, "nao-existe.txt")).Erro);
        Assert.Contains("caminho completo", Pedir(OperacoesArquivo.ListarPasta, "relativo").Erro);
    }

    [Fact]
    public async Task Pedido_pelo_hub_responde_com_o_mesmo_id()
    {
        var canal = new CanalArquivosDeTeste();
        var pedido = new PedidoArquivoAgente(Guid.NewGuid(), OperacoesArquivo.ListarPasta, _raiz);

        _transferencia.Receber(pedido, canal, CancellationToken.None);

        var resposta = await canal.Respostas.Reader.ReadAsync(TestContext.Current.CancellationToken).AsTask()
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(pedido.PedidoId, resposta.PedidoId);
        Assert.Null(resposta.Erro);
    }

    public void Dispose()
    {
        _transferencia.Dispose();
        Directory.Delete(_raiz, recursive: true);
    }

    private sealed class RelogioManual : TimeProvider
    {
        public DateTimeOffset Agora { get; set; } = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Agora;
    }

    private sealed class CanalArquivosDeTeste : ICanalArquivos
    {
        public Channel<RespostaArquivoAgente> Respostas { get; } = Channel.CreateUnbounded<RespostaArquivoAgente>();

        public Task ResponderAsync(RespostaArquivoAgente resposta, CancellationToken ct) => Respostas.Writer.WriteAsync(resposta, ct).AsTask();
    }
}
