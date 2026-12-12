using System.Security.Cryptography;
using JpHelpDesk.Api.DTOs.Arquivos;
using JpHelpDesk.Api.Exceptions;
using JpHelpDesk.Api.Hubs;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Repositories;
using Microsoft.AspNetCore.SignalR;

namespace JpHelpDesk.Api.Services.Agentes;

public interface IArquivosRemotosService
{
    // ---------- Equipe (HelpDesk Web) ----------

    /// <summary>Conteúdo de uma pasta (vazio = unidades). Permissão + trava local.</summary>
    Task<PastaResponse> ListarPastaAsync(Guid dispositivoId, string? caminho, CancellationToken cancellationToken);

    /// <summary>
    /// Abre o arquivo no computador e devolve quem copia os bytes. Erros até aqui viram respostas normais da API;
    /// depois que a cópia começa, uma falha só pode interromper a resposta.
    /// </summary>
    Task<DownloadRemoto> AbrirDownloadAsync(Guid dispositivoId, BaixarArquivoRequest request, string? ip, CancellationToken cancellationToken);

    /// <summary>Grava um arquivo novo no computador, bloco a bloco, direto do corpo da requisição (nada fica no servidor).</summary>
    Task<ArquivoEnviadoResponse> EnviarAsync(
        Guid dispositivoId, string pasta, string nome, string motivo, long? tamanhoBytes, Stream conteudo, string? ip,
        CancellationToken cancellationToken);

    // ---------- Agente (hub) ----------

    void ReceberResposta(Guid dispositivoId, RespostaArquivoAgente resposta);
}

/// <summary>Arquivo aberto no computador, pronto para ser copiado para a resposta HTTP.</summary>
public sealed class DownloadRemoto(string nome, long tamanhoBytes, Func<Stream, CancellationToken, Task> copiar)
{
    /// <summary>Nome do arquivo (sem a pasta), para o Content-Disposition.</summary>
    public string Nome { get; } = nome;

    public long TamanhoBytes { get; } = tamanhoBytes;

    /// <summary>Copia bloco a bloco, confere o SHA-256 no fim e registra na auditoria (sucesso ou falha).</summary>
    public Task CopiarParaAsync(Stream destino, CancellationToken cancellationToken) => copiar(destino, cancellationToken);
}

/// <summary>
/// Transferência de arquivos (Remote Management, Fase 5, parte 5b — ADR-020). Tudo passa pelo canal já autenticado do
/// agente, um bloco de 256 KB por pedido: o servidor só pede o próximo depois de entregar o anterior (ao navegador ou
/// ao agente), então guarda no máximo um bloco na memória e nada no disco. Os dois lados calculam o SHA-256 sobre os
/// mesmos bytes e comparam no fim; o hash, o tamanho e o caminho vão para a auditoria.
/// </summary>
public class ArquivosRemotosService(
    IDispositivoRepository dispositivos,
    IPermissaoTransferenciaService permissoes,
    IAuditoriaService auditoria,
    ConexoesAgentes conexoes,
    PedidosAgente pedidos,
    IHubContext<AgentesHub> hub,
    ILogger<ArquivosRemotosService> logger) : IArquivosRemotosService
{
    /// <summary>Nome da mensagem no agente (HelpDesk.Agent.Core.Contratos.ProtocoloAgente.MensagensServidor).</summary>
    public const string MensagemPedidoArquivo = "PedidoArquivo";

    private static readonly char[] CaracteresInvalidosNome = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    private sealed record Preparo(Usuario Usuario, Dispositivo Dispositivo, string Conexao);

    public async Task<PastaResponse> ListarPastaAsync(Guid dispositivoId, string? caminho, CancellationToken cancellationToken)
    {
        if (caminho is { Length: > LimitesArquivos.MaximoCaracteresCaminho })
        {
            throw new RegraNegocioException("O caminho deve ter no máximo 1024 caracteres.");
        }

        var preparo = await PrepararAsync(dispositivoId, null, null, cancellationToken);
        var resposta = await PerguntarAsync(dispositivoId, preparo.Conexao,
            id => new PedidoArquivoParaAgente(id, OperacoesArquivo.ListarPasta, caminho?.Trim()), LimitesArquivos.EsperaAbertura, cancellationToken);

        if (resposta.Erro is { } erro)
        {
            throw new ConflitoException(erro);
        }

        return new PastaResponse(resposta.Caminho ?? string.Empty, resposta.Itens ?? [], resposta.ItensOmitidos);
    }

    public async Task<DownloadRemoto> AbrirDownloadAsync(
        Guid dispositivoId, BaixarArquivoRequest request, string? ip, CancellationToken cancellationToken)
    {
        var caminho = request.Caminho.Trim();
        var motivo = ValidarMotivo(request.Motivo);
        var preparo = await PrepararAsync(dispositivoId, $"baixar \"{Resumir(caminho, 300)}\"", ip, cancellationToken);
        var contexto = Contexto(preparo, motivo);

        var aberto = await PerguntarParaAuditarAsync(preparo, ip, $"Baixar \"{Resumir(caminho, 400)}\"", contexto,
            id => new PedidoArquivoParaAgente(id, OperacoesArquivo.AbrirLeitura, caminho), LimitesArquivos.EsperaAbertura);

        if (aberto is not { TransferenciaId: { } transferenciaId, TamanhoBytes: { } tamanho, Caminho: { } real })
        {
            throw new ConflitoException("O computador respondeu de forma incompleta à abertura do arquivo.");
        }

        var nome = real[(real.LastIndexOf('\\') + 1)..];
        return new DownloadRemoto(nome, tamanho,
            (destino, ct) => CopiarDoAgenteAsync(preparo, ip, contexto, real, transferenciaId, tamanho, destino, ct));
    }

    public async Task<ArquivoEnviadoResponse> EnviarAsync(
        Guid dispositivoId, string pasta, string nome, string motivoInformado, long? tamanhoBytes, Stream conteudo, string? ip,
        CancellationToken cancellationToken)
    {
        nome = (nome ?? string.Empty).Trim();
        pasta = (pasta ?? string.Empty).Trim();
        if (nome.Length is 0 or > LimitesArquivos.MaximoCaracteresNome || nome.IndexOfAny(CaracteresInvalidosNome) >= 0 || nome.Any(char.IsControl))
        {
            throw new RegraNegocioException("Nome de arquivo inválido (até 255 caracteres, sem \\ / : * ? \" < > |).");
        }

        if (pasta.Length is 0 or > LimitesArquivos.MaximoCaracteresCaminho)
        {
            throw new RegraNegocioException("Informe a pasta de destino (até 1024 caracteres).");
        }

        if (tamanhoBytes is not { } tamanho)
        {
            throw new RegraNegocioException("O tamanho do arquivo (Content-Length) é obrigatório.");
        }

        if (tamanho > LimitesArquivos.MaximoBytes)
        {
            throw new ConteudoGrandeDemaisException($"O limite da transferência é {LimitesArquivos.MaximoBytes / (1024 * 1024)} MB.");
        }

        var motivo = ValidarMotivo(motivoInformado);
        var destino = pasta.TrimEnd('\\', '/') + "\\" + nome;
        var preparo = await PrepararAsync(dispositivoId, $"enviar \"{Resumir(destino, 300)}\"", ip, cancellationToken);
        var contexto = Contexto(preparo, motivo);
        var descricao = $"Enviar \"{Resumir(destino, 400)}\" ({tamanho} bytes)";

        var aberto = await PerguntarParaAuditarAsync(preparo, ip, descricao, contexto,
            id => new PedidoArquivoParaAgente(id, OperacoesArquivo.AbrirEscrita, destino, TamanhoBytes: tamanho),
            LimitesArquivos.EsperaAbertura);

        if (aberto.TransferenciaId is not { } transferenciaId)
        {
            throw new ConflitoException("O computador respondeu de forma incompleta à criação do arquivo.");
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long enviados = 0;
        try
        {
            while (enviados < tamanho)
            {
                var bloco = new byte[(int)Math.Min(LimitesArquivos.TamanhoBloco, tamanho - enviados)];
                var lidos = await conteudo.ReadAtLeastAsync(bloco, bloco.Length, throwOnEndOfStream: false, cancellationToken);
                if (lidos < bloco.Length)
                {
                    throw new RegraNegocioException("O envio terminou antes do tamanho informado.");
                }

                var posicao = enviados;
                var resposta = await PerguntarAsync(dispositivoId, preparo.Conexao,
                    id => new PedidoArquivoParaAgente(id, OperacoesArquivo.EscreverBloco, TransferenciaId: transferenciaId,
                        Posicao: posicao, Dados: bloco),
                    LimitesArquivos.EsperaBloco, cancellationToken);
                if (resposta.Erro is { } erro)
                {
                    throw new ConflitoException(erro);
                }

                hash.AppendData(bloco);
                enviados += lidos;
            }

            if (await conteudo.ReadAsync(new byte[1], cancellationToken) > 0)
            {
                throw new RegraNegocioException("O conteúdo é maior que o tamanho informado.");
            }

            var sha = Convert.ToHexStringLower(hash.GetHashAndReset());
            var concluido = await PerguntarAsync(dispositivoId, preparo.Conexao,
                id => new PedidoArquivoParaAgente(id, OperacoesArquivo.ConcluirEscrita, TransferenciaId: transferenciaId, Sha256: sha),
                LimitesArquivos.EsperaConclusao, cancellationToken);
            if (concluido.Erro is { } erroConclusao)
            {
                throw new ConflitoException(erroConclusao);
            }

            if (!string.Equals(concluido.Sha256, sha, StringComparison.OrdinalIgnoreCase) || concluido.Caminho is null)
            {
                throw new ConflitoException("O computador confirmou um arquivo diferente do enviado (SHA-256 não confere).");
            }

            await auditoria.RegistrarAsync(AcoesAuditoria.ArquivoEnviado,
                $"Arquivo enviado: \"{Resumir(concluido.Caminho, 400)}\" ({tamanho} bytes, SHA-256 {sha}). {contexto}",
                preparo.Usuario.Id, dispositivoId, ip, CancellationToken.None);
            logger.LogInformation("Arquivo enviado a {DispositivoId} por {UsuarioId}: {Bytes} bytes, SHA-256 {Sha}.",
                dispositivoId, preparo.Usuario.Id, tamanho, sha);

            return new ArquivoEnviadoResponse(concluido.Caminho, tamanho, sha);
        }
        catch (Exception e)
        {
            await DesistirAsync(preparo, ip, transferenciaId,
                $"{descricao} interrompido em {enviados} de {tamanho} bytes: {Causa(e)}. {contexto}", dispositivoId);
            throw;
        }
    }

    public void ReceberResposta(Guid dispositivoId, RespostaArquivoAgente resposta)
    {
        if (!pedidos.Responder(dispositivoId, resposta.PedidoId, resposta))
        {
            logger.LogWarning("Resposta de arquivo ignorada do dispositivo {DispositivoId} para o pedido {PedidoId}.", dispositivoId, resposta.PedidoId);
        }
    }

    // ---------- Apoio ----------

    private async Task CopiarDoAgenteAsync(
        Preparo preparo, string? ip, string contexto, string caminho, Guid transferenciaId, long tamanho, Stream destino,
        CancellationToken cancellationToken)
    {
        var dispositivoId = preparo.Dispositivo.Id;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long recebidos = 0;
        try
        {
            string? shaAgente = null;
            while (shaAgente is null)
            {
                var posicao = recebidos;
                var bloco = await PerguntarAsync(dispositivoId, preparo.Conexao,
                    id => new PedidoArquivoParaAgente(id, OperacoesArquivo.LerBloco, TransferenciaId: transferenciaId, Posicao: posicao),
                    LimitesArquivos.EsperaBloco, cancellationToken);
                if (bloco.Erro is { } erro)
                {
                    throw new ConflitoException(erro);
                }

                var dados = bloco.Dados ?? [];
                if (recebidos + dados.Length > tamanho || (dados.Length == 0 && bloco.Sha256 is null)
                    || (bloco.Sha256 is null && recebidos + dados.Length == tamanho))
                {
                    throw new ConflitoException("O computador enviou um bloco fora do combinado.");
                }

                await destino.WriteAsync(dados, cancellationToken);
                hash.AppendData(dados);
                recebidos += dados.Length;
                shaAgente = bloco.Sha256;
            }

            var sha = Convert.ToHexStringLower(hash.GetHashAndReset());
            if (recebidos != tamanho || !string.Equals(sha, shaAgente, StringComparison.OrdinalIgnoreCase))
            {
                throw new ConflitoException("O arquivo chegou diferente do lido no computador (SHA-256 não confere).");
            }

            await destino.FlushAsync(cancellationToken);
            await auditoria.RegistrarAsync(AcoesAuditoria.ArquivoBaixado,
                $"Arquivo baixado: \"{Resumir(caminho, 400)}\" ({tamanho} bytes, SHA-256 {sha}). {contexto}",
                preparo.Usuario.Id, dispositivoId, ip, CancellationToken.None);
            logger.LogInformation("Arquivo baixado de {DispositivoId} por {UsuarioId}: {Bytes} bytes, SHA-256 {Sha}.",
                dispositivoId, preparo.Usuario.Id, tamanho, sha);
        }
        catch (Exception e)
        {
            await DesistirAsync(preparo, ip, transferenciaId,
                $"Baixar \"{Resumir(caminho, 400)}\" interrompido em {recebidos} de {tamanho} bytes: {Causa(e)}. {contexto}", dispositivoId);
            throw;
        }
    }

    /// <summary>Permissão (negação auditada quando há o que auditar) → dispositivo ativo → trava local → online.</summary>
    private async Task<Preparo> PrepararAsync(Guid dispositivoId, string? descricaoNegacao, string? ip, CancellationToken cancellationToken)
    {
        Usuario usuario;
        try
        {
            usuario = await permissoes.GarantirPodeAgirAsync(cancellationToken);
        }
        catch (AcessoNegadoException) when (descricaoNegacao is not null)
        {
            await auditoria.RegistrarAsync(AcoesAuditoria.TransferenciaNegada,
                $"Tentativa sem a permissão 'Transferência de arquivos': {descricaoNegacao}.", null, dispositivoId, ip, cancellationToken);
            throw;
        }

        var dispositivo = await dispositivos.ObterPorIdAsync(dispositivoId, cancellationToken)
            ?? throw new RecursoNaoEncontradoException($"Dispositivo {dispositivoId} não encontrado.");
        if (!dispositivo.Ativo)
        {
            throw new RegraNegocioException("Dispositivo revogado.");
        }

        if (!dispositivo.TransferenciaArquivosHabilitado)
        {
            throw new RegraNegocioException(
                "A transferência de arquivos não está liberada neste computador. Ela é liberada na instalação do agente " +
                "(TRANSFERENCIA_ARQUIVOS=1) por um administrador da máquina.");
        }

        var conexao = conexoes.UltimaConexao(dispositivoId) ?? throw new ConflitoException("O computador está offline.");
        return new Preparo(usuario, dispositivo, conexao);
    }

    /// <summary>Abertura (leitura ou gravação): uma recusa do computador também vai para a auditoria.</summary>
    private async Task<RespostaArquivoAgente> PerguntarParaAuditarAsync(
        Preparo preparo, string? ip, string descricao, string contexto, Func<Guid, PedidoArquivoParaAgente> criar, TimeSpan limite)
    {
        string falha;
        try
        {
            var resposta = await PerguntarAsync(preparo.Dispositivo.Id, preparo.Conexao, criar, limite, CancellationToken.None);
            if (resposta.Erro is null)
            {
                return resposta;
            }

            falha = resposta.Erro;
        }
        catch (AppException e) when (e is SemRespostaDoAgenteException or ConflitoException)
        {
            falha = e.Message;
        }

        await auditoria.RegistrarAsync(AcoesAuditoria.TransferenciaFalhou, $"{descricao}: não foi feito ({Resumir(falha, 200)}). {contexto}",
            preparo.Usuario.Id, preparo.Dispositivo.Id, ip, CancellationToken.None);
        throw new ConflitoException(falha);
    }

    /// <summary>Interrompida no meio: o agente fecha (e apaga o parcial) e a auditoria registra até onde foi.</summary>
    private async Task DesistirAsync(Preparo preparo, string? ip, Guid transferenciaId, string detalhes, Guid dispositivoId)
    {
        try
        {
            await hub.Clients.Client(preparo.Conexao).SendAsync(MensagemPedidoArquivo,
                new PedidoArquivoParaAgente(Guid.CreateVersion7(), OperacoesArquivo.Cancelar, TransferenciaId: transferenciaId),
                CancellationToken.None);
        }
        catch (Exception e)
        {
            // Sem conexão: o agente fecha sozinho por ociosidade (2 min) ou pela queda.
            logger.LogWarning("Não foi possível cancelar a transferência {TransferenciaId}: {Erro}", transferenciaId, e.Message);
        }

        await auditoria.RegistrarAsync(AcoesAuditoria.TransferenciaFalhou, detalhes, preparo.Usuario.Id, dispositivoId, ip, CancellationToken.None);
    }

    private async Task<RespostaArquivoAgente> PerguntarAsync(
        Guid dispositivoId, string conexao, Func<Guid, PedidoArquivoParaAgente> criar, TimeSpan limite, CancellationToken cancellationToken)
    {
        var pedidoId = pedidos.Abrir<RespostaArquivoAgente>(dispositivoId, conexao);
        var espera = pedidos.EsperarAsync<RespostaArquivoAgente>(pedidoId, limite, cancellationToken);
        try
        {
            await hub.Clients.Client(conexao).SendAsync(MensagemPedidoArquivo, criar(pedidoId), CancellationToken.None);
        }
        catch (Exception e)
        {
            logger.LogWarning("Falha ao enviar pedido de arquivo a {DispositivoId}: {Erro}", dispositivoId, e.Message);
            pedidos.Desistir(pedidoId, "Não foi possível enviar o pedido ao computador.");
        }

        // A conexão pode ter caído entre a escolha e o envio: aí ninguém vai responder.
        if (!conexoes.EstaConectada(dispositivoId, conexao))
        {
            pedidos.FalharDaConexao(conexao);
        }

        return await espera;
    }

    private static string ValidarMotivo(string motivoInformado)
    {
        var motivo = (motivoInformado ?? string.Empty).Trim();
        return motivo.Length is >= 5 and <= 500 ? motivo : throw new RegraNegocioException("O motivo deve ter entre 5 e 500 caracteres.");
    }

    private static string Contexto(Preparo preparo, string motivo) =>
        $"Computador '{preparo.Dispositivo.Hostname}', técnico {preparo.Usuario.Nome}. Motivo: {Resumir(motivo, 200)}.";

    private static string Causa(Exception e) => e switch
    {
        OperationCanceledException => "o navegador desistiu ou a conexão caiu",
        AppException => e.Message,
        IOException => "falha na conexão com o navegador",
        _ => "erro inesperado"
    };

    private static string Resumir(string texto, int maximo) => texto.Length > maximo ? texto[..maximo] + "…" : texto;
}
