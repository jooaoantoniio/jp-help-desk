using System.Collections.Concurrent;
using System.Security.Cryptography;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Sistema;
using Microsoft.Extensions.Logging;

namespace HelpDesk.Agent.Communication;

/// <summary>Respostas de arquivos ao servidor (no runtime, método do hub; nos testes, um canal falso).</summary>
public interface ICanalArquivos
{
    Task ResponderAsync(RespostaArquivoAgente resposta, CancellationToken ct);
}

/// <summary>
/// Transferência de arquivos no agente (Fase 5, parte 5b — ADR-020). Cada pedido do servidor volta na hora (o trabalho
/// segue em segundo plano) e a resposta vai pelo método <c>ResponderArquivo</c> com o mesmo ID.
/// <list type="bullet">
/// <item>Tudo exige a trava local (agent.json "transferenciaArquivos", que o servidor não altera), conferida a cada
/// pedido: desligar a trava no meio de uma cópia interrompe a cópia.</item>
/// <item>Blocos em ordem, sem pular nem repetir, e o SHA-256 calculado aqui sobre os mesmos bytes: o servidor compara
/// com o dele. Na gravação, o arquivo só ganha o nome final se o tamanho e o hash conferirem.</item>
/// <item>No máximo <see cref="LimitesArquivos.MaximoTransferencias"/> abertas; uma parada por mais de
/// <see cref="LimitesArquivos.Ociosidade"/> (ou cuja conexão caiu) é fechada, e o arquivo parcial, apagado.</item>
/// <item>Cada pasta listada e cada cópia (início e fim, com tamanho e hash) vão para o log local e, como serviço, para o
/// Visualizador de Eventos.</item>
/// </list>
/// </summary>
public sealed class TransferenciaArquivos : IDisposable
{
    private readonly IArquivosSistema _arquivos;
    private readonly TravaTransferenciaArquivos _trava;
    private readonly TimeProvider _tempo;
    private readonly ILogger<TransferenciaArquivos> _logger;
    private readonly ConcurrentDictionary<Guid, Aberta> _abertas = new();
    private readonly ITimer _limpeza;

    private sealed class Aberta(ArquivoAberto arquivo, bool gravacao, CancellationToken conexao, DateTimeOffset agora) : IDisposable
    {
        public ArquivoAberto Arquivo { get; } = arquivo;
        public bool Gravacao { get; } = gravacao;
        public CancellationToken Conexao { get; } = conexao;
        public IncrementalHash Hash { get; } = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        public long Posicao { get; set; }
        public DateTimeOffset UltimoUso { get; set; } = agora;
        public object Trava { get; } = new();

        public void Dispose() => Hash.Dispose();
    }

    public TransferenciaArquivos(
        IArquivosSistema arquivos, TravaTransferenciaArquivos trava, TimeProvider tempo, ILogger<TransferenciaArquivos> logger)
    {
        _arquivos = arquivos;
        _trava = trava;
        _tempo = tempo;
        _logger = logger;
        _limpeza = tempo.CreateTimer(_ => FecharParadas(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
    }

    public bool Liberado() => _trava.Liberado();

    /// <summary>Transferências abertas agora (testes e diagnóstico).</summary>
    public int Abertas => _abertas.Count;

    public void Receber(PedidoArquivoAgente pedido, ICanalArquivos canal, CancellationToken conexao) =>
        _ = Task.Run(() => ProcessarEResponderAsync(pedido, canal, conexao), CancellationToken.None);

    private async Task ProcessarEResponderAsync(PedidoArquivoAgente pedido, ICanalArquivos canal, CancellationToken conexao)
    {
        var resposta = Processar(pedido, conexao);
        try
        {
            await canal.ResponderAsync(resposta, conexao);
        }
        catch (Exception e) when (e is not OperationCanceledException || conexao.IsCancellationRequested)
        {
            // Canal caiu: o servidor desiste sozinho (tempo-limite) e a transferência fecha por ociosidade.
            _logger.LogWarning("Não foi possível responder ao servidor: {Erro}", e.Message);
        }
    }

    /// <summary>Faz a operação e monta a resposta (síncrono: os testes chamam direto).</summary>
    internal RespostaArquivoAgente Processar(PedidoArquivoAgente pedido, CancellationToken conexao)
    {
        FecharParadas();

        if (pedido.Operacao == OperacoesArquivo.Cancelar)
        {
            if (pedido.TransferenciaId is { } id && _abertas.TryRemove(id, out var cancelada))
            {
                _logger.LogInformation("Transferência de arquivos cancelada pelo servidor: {Caminho}.", cancelada.Arquivo.Caminho);
                Fechar(cancelada);
            }

            return new RespostaArquivoAgente(pedido.PedidoId);
        }

        if (!_trava.Liberado())
        {
            _logger.LogWarning("Pedido de arquivo {Operacao} recusado: a transferência de arquivos não está liberada neste computador.", pedido.Operacao);
            if (pedido.TransferenciaId is { } id && _abertas.TryRemove(id, out var interrompida))
            {
                Fechar(interrompida);
            }

            return Erro(pedido, "A transferência de arquivos não está liberada neste computador (agent.json: transferenciaArquivos).");
        }

        try
        {
            return pedido.Operacao switch
            {
                OperacoesArquivo.ListarPasta => ListarPasta(pedido),
                OperacoesArquivo.AbrirLeitura => AbrirLeitura(pedido, conexao),
                OperacoesArquivo.LerBloco => ComTransferencia(pedido, gravacao: false, t => LerBloco(pedido, t)),
                OperacoesArquivo.AbrirEscrita => AbrirEscrita(pedido, conexao),
                OperacoesArquivo.EscreverBloco => ComTransferencia(pedido, gravacao: true, t => EscreverBloco(pedido, t)),
                OperacoesArquivo.ConcluirEscrita => ComTransferencia(pedido, gravacao: true, t => ConcluirEscrita(pedido, t)),
                _ => Erro(pedido, $"Operação desconhecida: {pedido.Operacao}.")
            };
        }
        catch (Exception e) when (Traduzir(e) is { } mensagem)
        {
            _logger.LogWarning("Pedido de arquivo {Operacao} ({Caminho}) não foi feito: {Mensagem}", pedido.Operacao, pedido.Caminho, mensagem);
            return Erro(pedido, mensagem);
        }
    }

    private RespostaArquivoAgente ListarPasta(PedidoArquivoAgente pedido)
    {
        if (string.IsNullOrWhiteSpace(pedido.Caminho))
        {
            _logger.LogInformation("Transferência de arquivos: unidades do computador listadas.");
            return new RespostaArquivoAgente(pedido.PedidoId, Caminho: string.Empty, Itens: _arquivos.ListarUnidades());
        }

        var pasta = _arquivos.ListarPasta(pedido.Caminho, LimitesArquivos.MaximoItensPasta);
        _logger.LogInformation("Transferência de arquivos: pasta listada {Caminho}.", pasta.Caminho);
        return new RespostaArquivoAgente(pedido.PedidoId, Caminho: pasta.Caminho, Itens: pasta.Itens, ItensOmitidos: pasta.Omitidos);
    }

    private RespostaArquivoAgente AbrirLeitura(PedidoArquivoAgente pedido, CancellationToken conexao)
    {
        if (_abertas.Count >= LimitesArquivos.MaximoTransferencias)
        {
            return Erro(pedido, "Já há transferências demais em andamento neste computador. Aguarde uma terminar.");
        }

        var arquivo = _arquivos.AbrirLeitura(pedido.Caminho ?? string.Empty);
        var id = Registrar(arquivo, gravacao: false, conexao);
        _logger.LogInformation("Transferência de arquivos: envio ao servidor iniciado de {Caminho} ({Tamanho} bytes).",
            arquivo.Caminho, arquivo.TamanhoBytes);
        return new RespostaArquivoAgente(pedido.PedidoId, Caminho: arquivo.Caminho, TransferenciaId: id, TamanhoBytes: arquivo.TamanhoBytes);
    }

    private RespostaArquivoAgente AbrirEscrita(PedidoArquivoAgente pedido, CancellationToken conexao)
    {
        if (_abertas.Count >= LimitesArquivos.MaximoTransferencias)
        {
            return Erro(pedido, "Já há transferências demais em andamento neste computador. Aguarde uma terminar.");
        }

        if (pedido.TamanhoBytes is not { } tamanho)
        {
            return Erro(pedido, "Tamanho do arquivo não informado.");
        }

        var arquivo = _arquivos.CriarParcial(pedido.Caminho ?? string.Empty, tamanho);
        var id = Registrar(arquivo, gravacao: true, conexao);
        _logger.LogInformation("Transferência de arquivos: recebimento iniciado para {Caminho} ({Tamanho} bytes).", arquivo.Caminho, tamanho);
        return new RespostaArquivoAgente(pedido.PedidoId, Caminho: arquivo.Caminho, TransferenciaId: id);
    }

    private RespostaArquivoAgente LerBloco(PedidoArquivoAgente pedido, Aberta t)
    {
        var restante = t.Arquivo.TamanhoBytes - t.Posicao;
        var dados = new byte[(int)Math.Min(LimitesArquivos.TamanhoBloco, restante)];
        var lidos = t.Arquivo.Fluxo.ReadAtLeast(dados, dados.Length, throwOnEndOfStream: false);
        if (lidos < dados.Length)
        {
            throw new ArquivoRecusadoException("O arquivo diminuiu durante a cópia. Tente de novo.");
        }

        t.Hash.AppendData(dados);
        t.Posicao += lidos;
        if (t.Posicao < t.Arquivo.TamanhoBytes)
        {
            return new RespostaArquivoAgente(pedido.PedidoId, Dados: dados);
        }

        var sha = Convert.ToHexStringLower(t.Hash.GetHashAndReset());
        _abertas.TryRemove(pedido.TransferenciaId!.Value, out _);
        Fechar(t);
        _logger.LogInformation("Transferência de arquivos: {Caminho} enviado ao servidor ({Tamanho} bytes, SHA-256 {Sha}).",
            t.Arquivo.Caminho, t.Arquivo.TamanhoBytes, sha);
        return new RespostaArquivoAgente(pedido.PedidoId, Dados: dados, Sha256: sha);
    }

    private RespostaArquivoAgente EscreverBloco(PedidoArquivoAgente pedido, Aberta t)
    {
        if (pedido.Dados is not { Length: > 0 and <= LimitesArquivos.TamanhoBloco } dados)
        {
            throw new ArquivoRecusadoException("Bloco vazio ou maior que o permitido.");
        }

        if (t.Posicao + dados.Length > t.Arquivo.TamanhoBytes)
        {
            throw new ArquivoRecusadoException("O servidor enviou mais bytes que o tamanho anunciado.");
        }

        t.Arquivo.Fluxo.Write(dados);
        t.Hash.AppendData(dados);
        t.Posicao += dados.Length;
        return new RespostaArquivoAgente(pedido.PedidoId);
    }

    private RespostaArquivoAgente ConcluirEscrita(PedidoArquivoAgente pedido, Aberta t)
    {
        if (t.Posicao != t.Arquivo.TamanhoBytes)
        {
            throw new ArquivoRecusadoException($"Faltaram bytes: chegaram {t.Posicao} de {t.Arquivo.TamanhoBytes}.");
        }

        var sha = Convert.ToHexStringLower(t.Hash.GetHashAndReset());
        if (!string.Equals(sha, pedido.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArquivoRecusadoException("O arquivo chegou diferente do enviado (o SHA-256 não confere). Nada foi gravado.");
        }

        _abertas.TryRemove(pedido.TransferenciaId!.Value, out _);
        string final;
        try
        {
            final = _arquivos.Concluir(t.Arquivo);
        }
        finally
        {
            t.Dispose();
        }

        _logger.LogInformation("Transferência de arquivos: {Caminho} recebido do servidor ({Tamanho} bytes, SHA-256 {Sha}).",
            final, t.Arquivo.TamanhoBytes, sha);
        return new RespostaArquivoAgente(pedido.PedidoId, Caminho: final, TamanhoBytes: t.Arquivo.TamanhoBytes, Sha256: sha);
    }

    /// <summary>Operação numa transferência aberta: confere ID, sentido e ordem; qualquer erro fecha a transferência.</summary>
    private RespostaArquivoAgente ComTransferencia(PedidoArquivoAgente pedido, bool gravacao, Func<Aberta, RespostaArquivoAgente> operacao)
    {
        if (pedido.TransferenciaId is not { } id || !_abertas.TryGetValue(id, out var t) || t.Gravacao != gravacao)
        {
            return Erro(pedido, "Transferência desconhecida ou já encerrada (pode ter ficado parada por tempo demais).");
        }

        lock (t.Trava)
        {
            if (pedido.Operacao != OperacoesArquivo.ConcluirEscrita && pedido.Posicao != t.Posicao)
            {
                Encerrar(id, t);
                return Erro(pedido, "Bloco fora de ordem: a transferência foi interrompida.");
            }

            t.UltimoUso = _tempo.GetUtcNow();
            try
            {
                return operacao(t);
            }
            catch
            {
                Encerrar(id, t);
                throw;
            }
        }
    }

    private Guid Registrar(ArquivoAberto arquivo, bool gravacao, CancellationToken conexao)
    {
        var id = Guid.NewGuid();
        _abertas[id] = new Aberta(arquivo, gravacao, conexao, _tempo.GetUtcNow());
        return id;
    }

    private void Encerrar(Guid id, Aberta t)
    {
        if (_abertas.TryRemove(id, out _))
        {
            _logger.LogWarning("Transferência de arquivos interrompida: {Caminho}.", t.Arquivo.Caminho);
            Fechar(t);
        }
    }

    /// <summary>Fecha transferências paradas há tempo demais ou cuja conexão caiu (o parcial de uma gravação é apagado).</summary>
    private void FecharParadas()
    {
        var limite = _tempo.GetUtcNow() - LimitesArquivos.Ociosidade;
        foreach (var (id, t) in _abertas)
        {
            if ((t.UltimoUso < limite || t.Conexao.IsCancellationRequested) && _abertas.TryRemove(id, out _))
            {
                _logger.LogWarning("Transferência de arquivos abandonada (parada ou sem conexão): {Caminho}.", t.Arquivo.Caminho);
                lock (t.Trava)
                {
                    Fechar(t);
                }
            }
        }
    }

    private void Fechar(Aberta t)
    {
        try
        {
            if (t.Gravacao)
            {
                _arquivos.Descartar(t.Arquivo);
            }
            else
            {
                t.Arquivo.Dispose();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Falha ao fechar a transferência de {Caminho}: {Erro}", t.Arquivo.Caminho, e.Message);
        }
        finally
        {
            t.Dispose();
        }
    }

    private static RespostaArquivoAgente Erro(PedidoArquivoAgente pedido, string mensagem) => new(pedido.PedidoId, Erro: mensagem);

    /// <summary>Mensagem para o técnico (o servidor sempre recebe uma resposta, mesmo num erro inesperado).</summary>
    private static string? Traduzir(Exception e) => e switch
    {
        ArquivoRecusadoException => e.Message,
        FileNotFoundException or DirectoryNotFoundException => "Arquivo ou pasta não encontrado.",
        UnauthorizedAccessException => "O Windows negou o acesso a este item.",
        IOException => "Erro de leitura ou gravação: " + e.Message,
        _ => "Falha inesperada no agente: " + e.Message
    };

    public void Dispose()
    {
        _limpeza.Dispose();
        foreach (var (id, t) in _abertas)
        {
            if (_abertas.TryRemove(id, out _))
            {
                Fechar(t);
            }
        }
    }
}
