using JpHelpDesk.Api.DTOs.Agentes;
using JpHelpDesk.Api.DTOs.Comandos;
using JpHelpDesk.Api.DTOs.Common;
using JpHelpDesk.Api.Exceptions;
using JpHelpDesk.Api.Hubs;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Models.Enums;
using JpHelpDesk.Api.Repositories;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace JpHelpDesk.Api.Services.Agentes;

public interface IComandoRemotoService
{
    // ---------- Técnico (HelpDesk Web) ----------

    /// <summary>Registra o comando e o envia ao agente. A execução é assíncrona: acompanhe por <see cref="ObterAsync"/>.</summary>
    Task<ComandoResumoResponse> ExecutarAsync(Guid dispositivoId, ExecutarComandoRequest request, string? ip, CancellationToken cancellationToken);

    /// <summary>Pede ao agente que encerre o comando (o status final chega pelo agente).</summary>
    Task<ComandoResumoResponse> CancelarAsync(Guid dispositivoId, Guid comandoId, string? ip, CancellationToken cancellationToken);

    /// <summary>Comando com a saída a partir de uma sequência (leitura incremental).</summary>
    Task<ComandoResponse> ObterAsync(Guid dispositivoId, Guid comandoId, int aPartirDe, CancellationToken cancellationToken);

    Task<ResultadoPaginado<ComandoResumoResponse>> ListarAsync(Guid dispositivoId, PaginacaoQuery paginacao, CancellationToken cancellationToken);

    // ---------- Agente (hub) ----------

    /// <summary>O agente começou o processo. false = o comando não deve mais rodar (cancelado/interrompido antes).</summary>
    Task<bool> IniciarAsync(Guid dispositivoId, Guid comandoId, CancellationToken cancellationToken);

    Task AdicionarSaidaAsync(Guid dispositivoId, SaidaComandoAgente saida, CancellationToken cancellationToken);

    Task FinalizarAsync(Guid dispositivoId, FinalizacaoComandoAgente finalizacao, CancellationToken cancellationToken);

    /// <summary>A conexão do hub caiu: os comandos enviados por ela ficam como interrompidos (o agente os encerra).</summary>
    Task InterromperDaConexaoAsync(string conexaoId, CancellationToken cancellationToken);
}

/// <summary>Terminal remoto: comandos avulsos de PowerShell/CMD (Remote Management, Fase 3 — ADR-014).</summary>
public class ComandoRemotoService(
    IComandoRepository comandos,
    IDispositivoRepository dispositivos,
    IPermissaoTerminalService permissoes,
    IAuditoriaService auditoria,
    ConexoesAgentes conexoes,
    IHubContext<AgentesHub> hub,
    TimeProvider timeProvider,
    ILogger<ComandoRemotoService> logger) : IComandoRemotoService
{
    /// <summary>Nomes das mensagens no agente (HelpDesk.Agent.Core.Contratos.ProtocoloAgente.MensagensServidor).</summary>
    public const string MensagemExecutarComando = "ExecutarComando";
    public const string MensagemCancelarComando = "CancelarComando";

    /// <summary>Status finais que o agente pode informar (INTERROMPIDO é só do servidor).</summary>
    private static readonly Dictionary<string, StatusComando> FinaisDoAgente = new()
    {
        ["CONCLUIDO"] = StatusComando.Concluido,
        ["FALHOU"] = StatusComando.Falhou,
        ["TEMPO_ESGOTADO"] = StatusComando.TempoEsgotado,
        ["CANCELADO"] = StatusComando.Cancelado,
        ["RECUSADO"] = StatusComando.Recusado
    };

    public async Task<ComandoResumoResponse> ExecutarAsync(
        Guid dispositivoId, ExecutarComandoRequest request, string? ip, CancellationToken cancellationToken)
    {
        Usuario usuario;
        try
        {
            usuario = await permissoes.GarantirPodeExecutarAsync(cancellationToken);
        }
        catch (AcessoNegadoException)
        {
            // Tentativa sem permissão também fica na auditoria (sinal de abuso ou de configuração errada).
            await auditoria.RegistrarAsync(AcoesAuditoria.ComandoNegado,
                "Tentativa de executar comando sem a permissão 'Terminal remoto'.", null, dispositivoId, ip, cancellationToken);
            throw;
        }

        var comandoTexto = request.Comando.Trim();
        var motivo = request.Motivo.Trim();
        if (comandoTexto.Length == 0)
        {
            throw new RegraNegocioException("O comando é obrigatório.");
        }

        if (motivo.Length < LimitesComando.MinimoCaracteresMotivo)
        {
            throw new RegraNegocioException("O motivo deve ter entre 5 e 500 caracteres.");
        }

        // "cmd /c" executa só até a primeira quebra de linha: o resto seria ignorado sem aviso.
        if (request.Shell == ShellComando.Cmd && comandoTexto.AsSpan().ContainsAny('\r', '\n'))
        {
            throw new RegraNegocioException("No CMD o comando deve ter uma linha só (use & para encadear). Para scripts, use PowerShell.");
        }

        var dispositivo = await dispositivos.ObterPorIdAsync(dispositivoId, cancellationToken)
            ?? throw new RecursoNaoEncontradoException($"Dispositivo {dispositivoId} não encontrado.");

        if (!dispositivo.Ativo)
        {
            throw new RegraNegocioException("Dispositivo revogado não recebe comandos.");
        }

        if (!dispositivo.TerminalRemotoHabilitado)
        {
            throw new RegraNegocioException(
                "O terminal remoto não está liberado neste computador. Ele é liberado na instalação do agente (TERMINAL_REMOTO=1) por um administrador da máquina.");
        }

        var emAndamento = await comandos.ObterEmAndamentoAsync(dispositivoId, cancellationToken);
        if (emAndamento is not null && !await ExpirarSeAtrasadoAsync(emAndamento, cancellationToken))
        {
            throw new ConflitoException("Já existe um comando em execução neste computador. Aguarde ou cancele-o.");
        }

        var conexao = conexoes.UltimaConexao(dispositivoId)
            ?? throw new ConflitoException("O computador está offline.");

        var agora = timeProvider.GetUtcNow();
        var comando = new ComandoRemoto
        {
            Id = Guid.CreateVersion7(agora),
            DispositivoId = dispositivoId,
            UsuarioId = usuario.Id,
            Usuario = usuario,
            Shell = request.Shell!.Value,
            Comando = comandoTexto,
            Motivo = motivo,
            TimeoutSegundos = request.TimeoutSegundos ?? LimitesComando.TimeoutPadraoSegundos,
            Status = StatusComando.Pendente,
            ConexaoId = conexao,
            SolicitadoEm = agora,
            Ip = ip
        };
        comandos.Adicionar(comando);

        try
        {
            await comandos.SalvarAlteracoesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Índice único "um em andamento por dispositivo": outro técnico executou no mesmo instante.
            throw new ConflitoException("Já existe um comando em execução neste computador. Aguarde ou cancele-o.");
        }

        await auditoria.RegistrarAsync(AcoesAuditoria.ComandoSolicitado,
            $"{comando.Shell.ToApiString()} em '{dispositivo.Hostname}' por {usuario.Nome} (timeout {comando.TimeoutSegundos} s). " +
            $"Motivo: {Resumir(motivo, 200)}. Comando: {Resumir(comandoTexto, 500)}",
            usuario.Id, dispositivoId, ip, cancellationToken);

        await hub.Clients.Client(conexao).SendAsync(MensagemExecutarComando,
            new ComandoParaAgente(comando.Id, comando.Shell.ToApiString(), comando.Comando, comando.TimeoutSegundos),
            cancellationToken);

        // A conexão pode ter caído entre a escolha e o envio: aí ninguém vai responder.
        if (!conexoes.EstaConectada(dispositivoId, conexao))
        {
            await FinalizarPeloServidorAsync(comando, StatusComando.Interrompido, "O computador desconectou antes de receber o comando.", cancellationToken);
        }

        logger.LogInformation("Comando {ComandoId} enviado a {DispositivoId} por {UsuarioId}.", comando.Id, dispositivoId, usuario.Id);
        return ComandoResumoResponse.FromEntity(comando);
    }

    public async Task<ComandoResumoResponse> CancelarAsync(Guid dispositivoId, Guid comandoId, string? ip, CancellationToken cancellationToken)
    {
        var usuario = await permissoes.GarantirPodeExecutarAsync(cancellationToken);
        var comando = await ObterDoDispositivoAsync(dispositivoId, comandoId, cancellationToken);

        if (!comando.Status.EmAndamento() || await ExpirarSeAtrasadoAsync(comando, cancellationToken))
        {
            throw new ConflitoException("O comando já terminou.");
        }

        var agora = timeProvider.GetUtcNow();
        comando.CancelamentoSolicitadoEm ??= agora;
        comando.CanceladoPorId = usuario.Id;
        comando.CanceladoPor = usuario;
        await comandos.SalvarAlteracoesAsync(cancellationToken);

        await auditoria.RegistrarAsync(AcoesAuditoria.ComandoCancelado,
            $"Comando {comando.Id} cancelado por {usuario.Nome}.", usuario.Id, dispositivoId, ip, cancellationToken);

        if (comando.ConexaoId is { } conexao && conexoes.EstaConectada(dispositivoId, conexao))
        {
            await hub.Clients.Client(conexao).SendAsync(MensagemCancelarComando, comando.Id, cancellationToken);
        }
        else
        {
            // Sem canal com o agente (ele encerra os comandos ao perder a conexão): encerra aqui.
            await FinalizarPeloServidorAsync(comando, StatusComando.Cancelado, "Cancelado com o computador desconectado.", cancellationToken);
        }

        return ComandoResumoResponse.FromEntity(comando);
    }

    public async Task<ComandoResponse> ObterAsync(Guid dispositivoId, Guid comandoId, int aPartirDe, CancellationToken cancellationToken)
    {
        await permissoes.GarantirPodeConsultarAsync(cancellationToken);
        var comando = await ObterDoDispositivoAsync(dispositivoId, comandoId, cancellationToken);
        await ExpirarSeAtrasadoAsync(comando, cancellationToken);

        var saidas = await comandos.ListarSaidasAsync(comandoId, aPartirDe, cancellationToken);
        return new ComandoResponse(
            ComandoResumoResponse.FromEntity(comando),
            [.. saidas.Select(s => new SaidaComandoResponse(s.Sequencia, s.Fluxo, s.Texto))]);
    }

    public async Task<ResultadoPaginado<ComandoResumoResponse>> ListarAsync(Guid dispositivoId, PaginacaoQuery paginacao, CancellationToken cancellationToken)
    {
        await permissoes.GarantirPodeConsultarAsync(cancellationToken);
        _ = await dispositivos.ObterPorIdAsync(dispositivoId, cancellationToken)
            ?? throw new RecursoNaoEncontradoException($"Dispositivo {dispositivoId} não encontrado.");

        var pagina = await comandos.ListarAsync(dispositivoId, paginacao, cancellationToken);
        return pagina.Map(ComandoResumoResponse.FromEntity);
    }

    // ---------- Agente ----------

    public async Task<bool> IniciarAsync(Guid dispositivoId, Guid comandoId, CancellationToken cancellationToken)
    {
        var comando = await ObterDoAgenteAsync(dispositivoId, comandoId, cancellationToken);
        if (comando.Status != StatusComando.Pendente || comando.CancelamentoSolicitadoEm is not null)
        {
            return false;
        }

        comando.Status = StatusComando.Executando;
        comando.IniciadoEm = timeProvider.GetUtcNow();
        await comandos.SalvarAlteracoesAsync(cancellationToken);
        return true;
    }

    public async Task AdicionarSaidaAsync(Guid dispositivoId, SaidaComandoAgente saida, CancellationToken cancellationToken)
    {
        var comando = await ObterDoAgenteAsync(dispositivoId, saida.ComandoId!.Value, cancellationToken);
        if (!comando.Status.EmAndamento() || saida.Texto.Length == 0)
        {
            return; // terminou (ex.: cancelado pelo servidor): o resto da saída não interessa
        }

        var fluxo = saida.Fluxo.ToUpperInvariant() switch
        {
            "SAIDA" => FluxoSaida.Saida,
            "ERRO" => FluxoSaida.Erro,
            _ => throw new HubException("Fluxo de saída inválido.")
        };

        // Limite também no servidor: um agente com defeito não enche o banco.
        var restante = LimitesComando.MaximoCaracteresSaida - comando.CaracteresSaida;
        if (restante <= 0)
        {
            comando.SaidaTruncada = true;
            await comandos.SalvarAlteracoesAsync(cancellationToken);
            return;
        }

        var texto = saida.Texto.Length > restante ? saida.Texto[..restante] : saida.Texto;
        comando.SaidaTruncada |= texto.Length < saida.Texto.Length;
        comando.CaracteresSaida += texto.Length;
        comandos.AdicionarSaida(new SaidaComando { ComandoId = comando.Id, Sequencia = saida.Sequencia, Fluxo = fluxo, Texto = texto });

        try
        {
            await comandos.SalvarAlteracoesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Mesma sequência duas vezes: o primeiro envio vale (o escopo do hub é descartado a cada chamada).
            logger.LogWarning("Trecho {Sequencia} do comando {ComandoId} repetido; ignorado.", saida.Sequencia, comando.Id);
        }
    }

    public async Task FinalizarAsync(Guid dispositivoId, FinalizacaoComandoAgente finalizacao, CancellationToken cancellationToken)
    {
        if (!FinaisDoAgente.TryGetValue(finalizacao.Status.ToUpperInvariant(), out var status))
        {
            throw new HubException("Status final inválido.");
        }

        var comando = await ObterDoAgenteAsync(dispositivoId, finalizacao.ComandoId!.Value, cancellationToken);
        if (!comando.Status.EmAndamento())
        {
            return; // o servidor já encerrou (cancelado offline, interrompido, sem resposta)
        }

        comando.Status = status;
        comando.CodigoSaida = status == StatusComando.Concluido ? finalizacao.CodigoSaida : null;
        comando.Mensagem = string.IsNullOrWhiteSpace(finalizacao.Mensagem) ? null : Resumir(finalizacao.Mensagem.Trim(), 500);
        comando.SaidaTruncada |= finalizacao.SaidaTruncada;
        comando.FinalizadoEm = timeProvider.GetUtcNow();
        await comandos.SalvarAlteracoesAsync(cancellationToken);

        logger.LogInformation("Comando {ComandoId} terminou: {Status} (código {Codigo}).", comando.Id, status, comando.CodigoSaida);
    }

    public async Task InterromperDaConexaoAsync(string conexaoId, CancellationToken cancellationToken)
    {
        var abertos = await comandos.ListarEmAndamentoDaConexaoAsync(conexaoId, cancellationToken);
        if (abertos.Count == 0)
        {
            return;
        }

        var agora = timeProvider.GetUtcNow();
        foreach (var comando in abertos)
        {
            comando.Status = comando.CancelamentoSolicitadoEm is null ? StatusComando.Interrompido : StatusComando.Cancelado;
            comando.Mensagem = "A conexão com o computador caiu durante a execução; o agente encerra o processo.";
            comando.FinalizadoEm = agora;
        }

        await comandos.SalvarAlteracoesAsync(cancellationToken);
        logger.LogWarning("{Quantidade} comando(s) interrompido(s) pela queda da conexão {ConexaoId}.", abertos.Count, conexaoId);
    }

    // ---------- Apoio ----------

    private async Task<ComandoRemoto> ObterDoDispositivoAsync(Guid dispositivoId, Guid comandoId, CancellationToken cancellationToken)
    {
        var comando = await comandos.ObterAsync(comandoId, cancellationToken);
        return comando is not null && comando.DispositivoId == dispositivoId
            ? comando
            : throw new RecursoNaoEncontradoException($"Comando {comandoId} não encontrado neste dispositivo.");
    }

    /// <summary>Um agente só mexe nos comandos do próprio dispositivo (o ID vem do token, nunca da mensagem).</summary>
    private async Task<ComandoRemoto> ObterDoAgenteAsync(Guid dispositivoId, Guid comandoId, CancellationToken cancellationToken)
    {
        var comando = await comandos.ObterAsync(comandoId, cancellationToken);
        return comando is not null && comando.DispositivoId == dispositivoId
            ? comando
            : throw new HubException("Comando desconhecido.");
    }

    /// <summary>
    /// Comando que passou do timeout com folga sem o agente avisar (agente travado, aviso perdido): marcado como
    /// interrompido para liberar o dispositivo. Devolve true se expirou.
    /// </summary>
    private async Task<bool> ExpirarSeAtrasadoAsync(ComandoRemoto comando, CancellationToken cancellationToken)
    {
        var limite = comando.SolicitadoEm + TimeSpan.FromSeconds(comando.TimeoutSegundos) + LimitesComando.MargemSemResposta;
        if (!comando.Status.EmAndamento() || timeProvider.GetUtcNow() <= limite)
        {
            return false;
        }

        await FinalizarPeloServidorAsync(comando, StatusComando.Interrompido, "O agente não informou o fim do comando no tempo esperado.", cancellationToken);
        return true;
    }

    private async Task FinalizarPeloServidorAsync(ComandoRemoto comando, StatusComando status, string mensagem, CancellationToken cancellationToken)
    {
        comando.Status = status;
        comando.Mensagem = mensagem;
        comando.FinalizadoEm = timeProvider.GetUtcNow();
        await comandos.SalvarAlteracoesAsync(cancellationToken);
    }

    private static string Resumir(string texto, int maximo) =>
        texto.Length > maximo ? texto[..(maximo - 1)] + "…" : texto;
}
