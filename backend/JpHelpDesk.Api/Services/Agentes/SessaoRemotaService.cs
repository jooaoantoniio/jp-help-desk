using JpHelpDesk.Api.DTOs.AcessoRemoto;
using JpHelpDesk.Api.DTOs.Agentes;
using JpHelpDesk.Api.DTOs.Common;
using JpHelpDesk.Api.Exceptions;
using JpHelpDesk.Api.Hubs;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Models.Enums;
using JpHelpDesk.Api.Repositories;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace JpHelpDesk.Api.Services.Agentes;

public interface ISessaoRemotaService
{
    // ---------- Técnico (hub /hubs/acesso-remoto) ----------

    /// <summary>Registra o pedido e o envia ao agente, que pergunta ao usuário da máquina.</summary>
    Task<SessaoRemotaIniciadaResponse> IniciarAsync(int usuarioId, IniciarSessaoRemotaRequest request, string conexaoTecnico, string? ip, CancellationToken cancellationToken);

    /// <summary>Resposta SDP ou candidato ICE do navegador para o agente.</summary>
    Task EnviarSinalDoTecnicoAsync(int usuarioId, string conexaoTecnico, SinalSessaoRequest sinal, CancellationToken cancellationToken);

    Task EncerrarPeloTecnicoAsync(int usuarioId, string conexaoTecnico, Guid sessaoId, string? ip, CancellationToken cancellationToken);

    Task<ResultadoPaginado<SessaoRemotaResponse>> ListarAsync(Guid dispositivoId, PaginacaoQuery paginacao, CancellationToken cancellationToken);

    /// <summary>A permissão "Acesso não assistido" do técnico foi retirada: as sessões dele nesse modo acabam agora.</summary>
    Task EncerrarNaoAssistidasDoUsuarioAsync(int usuarioId, string mensagem, string? ip, CancellationToken cancellationToken);

    // ---------- Agente (hub /hubs/agentes) ----------

    Task AtualizarPeloAgenteAsync(Guid dispositivoId, AtualizacaoSessaoAgente atualizacao, CancellationToken cancellationToken);

    /// <summary>Oferta SDP ou candidato ICE do agente para o navegador.</summary>
    Task EnviarSinalDoAgenteAsync(Guid dispositivoId, SinalSessaoRequest sinal, CancellationToken cancellationToken);

    // ---------- Quedas ----------

    /// <summary>A conexão (do agente ou do técnico) caiu: as sessões dela terminam e o outro lado é avisado.</summary>
    Task InterromperDaConexaoAsync(string conexaoId, CancellationToken cancellationToken);
}

/// <summary>
/// Acesso remoto assistido e não assistido (Remote Management, Fase 4 — ADR-015 a ADR-018). O servidor nunca vê a tela: ele registra a
/// sessão, repassa a sinalização WebRTC só entre as duas conexões donas da sessão (o técnico que pediu e o agente que
/// recebeu) e audita início, resposta do usuário e fim.
/// </summary>
public class SessaoRemotaService(
    ISessaoRemotaRepository sessoes,
    IDispositivoRepository dispositivos,
    IUsuarioRepository usuarios,
    IAuditoriaService auditoria,
    ConexoesAgentes conexoes,
    ServidoresIce servidoresIce,
    IHubContext<AgentesHub> hubAgentes,
    IHubContext<AcessoRemotoHub> hubTecnicos,
    TimeProvider timeProvider,
    IOptions<AcessoRemotoOptions> opcoes,
    ILogger<SessaoRemotaService> logger) : ISessaoRemotaService
{
    /// <summary>Mensagens para o agente (HelpDesk.Agent.Core.Contratos.ProtocoloAgente.MensagensServidor).</summary>
    public const string MensagemIniciarSessao = "IniciarSessaoRemota";
    public const string MensagemSinalSessao = "SinalSessaoRemota";
    public const string MensagemEncerrarSessao = "EncerrarSessaoRemota";

    /// <summary>Mensagens para o navegador do técnico.</summary>
    public const string MensagemSessaoAtualizada = "SessaoAtualizada";
    public const string MensagemSinal = "Sinal";

    /// <summary>Status que o agente pode informar e a ordem em que acontecem (não se volta atrás).</summary>
    private static readonly Dictionary<string, StatusSessaoRemota> StatusDoAgente = new()
    {
        ["AGUARDANDO_ACEITE"] = StatusSessaoRemota.AguardandoAceite,
        ["CONECTANDO"] = StatusSessaoRemota.Conectando,
        ["ATIVA"] = StatusSessaoRemota.Ativa,
        ["RECUSADA"] = StatusSessaoRemota.Recusada,
        ["ENCERRADA"] = StatusSessaoRemota.Encerrada,
        ["FALHOU"] = StatusSessaoRemota.Falhou
    };

    // ---------- Técnico ----------

    public async Task<SessaoRemotaIniciadaResponse> IniciarAsync(
        int usuarioId, IniciarSessaoRemotaRequest request, string conexaoTecnico, string? ip, CancellationToken cancellationToken)
    {
        var usuario = await ObterTecnicoAsync(usuarioId, cancellationToken);
        var motivo = request.Motivo.Trim();
        if (motivo.Length < LimitesSessaoRemota.MinimoCaracteresMotivo)
        {
            throw new RegraNegocioException("O motivo deve ter entre 5 e 500 caracteres.");
        }

        var dispositivoId = request.DispositivoId!.Value;
        await VerificarLimiteDePedidosAsync(usuario, dispositivoId, cancellationToken);

        var dispositivo = await dispositivos.ObterPorIdAsync(dispositivoId, cancellationToken)
            ?? throw new RecursoNaoEncontradoException($"Dispositivo {dispositivoId} não encontrado.");
        if (!dispositivo.Ativo)
        {
            throw new RegraNegocioException("Dispositivo revogado não aceita acesso remoto.");
        }

        // Não assistido: duas chaves — a permissão do técnico (aqui) e a trava local na máquina (informada pelo agente
        // e conferida de novo por ele no pedido).
        if (request.NaoAssistido)
        {
            if (!PermissaoAcessoNaoAssistidoService.PodeUsar(usuario))
            {
                throw new AcessoNegadoException("Você não tem a permissão 'Acesso não assistido'. Peça a um administrador.");
            }

            if (!dispositivo.AcessoNaoAssistidoHabilitado)
            {
                throw new RegraNegocioException(
                    "Este computador não liberou o acesso não assistido (trava local no agente). Peça o acesso com o aceite do usuário.");
            }
        }

        var emAndamento = await sessoes.ObterEmAndamentoAsync(dispositivoId, cancellationToken);
        if (emAndamento is not null && !await ExpirarSeAbandonadaAsync(emAndamento, cancellationToken))
        {
            throw new ConflitoException($"Já existe uma sessão de acesso remoto neste computador ({emAndamento.Usuario.Nome}).");
        }

        var conexaoAgente = conexoes.UltimaConexao(dispositivoId)
            ?? throw new ConflitoException("O computador está offline.");

        var sessaoWindows = EscolherSessaoWindows(dispositivoId, request.SessaoWindows);

        var agora = timeProvider.GetUtcNow();
        var sessao = new SessaoRemota
        {
            Id = Guid.CreateVersion7(agora),
            DispositivoId = dispositivoId,
            Dispositivo = dispositivo,
            UsuarioId = usuario.Id,
            Usuario = usuario,
            Modo = request.NaoAssistido ? ModoSessaoRemota.NaoAssistido : ModoSessaoRemota.Assistido,
            Status = StatusSessaoRemota.Solicitada,
            Motivo = motivo,
            Controle = request.Controle,
            ConexaoAgenteId = conexaoAgente,
            ConexaoTecnicoId = conexaoTecnico,
            SolicitadaEm = agora,
            Ip = ip
        };
        sessoes.Adicionar(sessao);

        try
        {
            await sessoes.SalvarAlteracoesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Índice único "uma por vez": outro técnico pediu no mesmo instante.
            throw new ConflitoException("Já existe uma sessão de acesso remoto neste computador.");
        }

        await auditoria.RegistrarAsync(AcoesAuditoria.SessaoRemotaSolicitada,
            $"Acesso remoto {DescreverTipo(sessao)} ({DescreverModo(sessao)}) a '{dispositivo.Hostname}'{DescreverSessaoWindows(sessaoWindows)} pedido por {usuario.Nome}. Motivo: {Resumir(motivo, 300)}",
            usuario.Id, dispositivoId, ip, cancellationToken);

        var servidores = servidoresIce.Para(sessao.Id);
        await hubAgentes.Clients.Client(conexaoAgente).SendAsync(MensagemIniciarSessao,
            new SessaoParaAgente(sessao.Id, usuario.Nome, motivo, servidores, sessao.Controle, sessao.Modo == ModoSessaoRemota.NaoAssistido,
                sessaoWindows?.Id),
            cancellationToken);

        // A conexão pode ter caído entre a escolha e o envio: aí ninguém vai responder.
        if (!conexoes.EstaConectada(dispositivoId, conexaoAgente))
        {
            await FinalizarAsync(sessao, StatusSessaoRemota.Interrompida, "O computador desconectou antes de receber o pedido.", null, cancellationToken);
        }

        logger.LogInformation("Sessão remota {SessaoId} pedida para {DispositivoId} por {UsuarioId}.", sessao.Id, dispositivoId, usuario.Id);
        return new SessaoRemotaIniciadaResponse(SessaoRemotaResponse.FromEntity(sessao), servidores);
    }

    public async Task EnviarSinalDoTecnicoAsync(int usuarioId, string conexaoTecnico, SinalSessaoRequest sinal, CancellationToken cancellationToken)
    {
        if (sinal.Tipo is not (TiposSinal.Resposta or TiposSinal.Candidato))
        {
            throw new RegraNegocioException("O navegador só envia 'answer' ou 'candidate'.");
        }

        var sessao = await ObterDoTecnicoAsync(usuarioId, conexaoTecnico, sinal.SessaoId!.Value, cancellationToken);
        if (!sessao.Status.EmAndamento() || sessao.ConexaoAgenteId is null)
        {
            return; // terminou: sinal atrasado, sem efeito
        }

        await hubAgentes.Clients.Client(sessao.ConexaoAgenteId).SendAsync(MensagemSinalSessao,
            new SinalParaAgente(sessao.Id, sinal.Tipo, sinal.Sdp, sinal.Candidato, sinal.SdpMid, sinal.SdpMLineIndex), cancellationToken);
    }

    public async Task EncerrarPeloTecnicoAsync(int usuarioId, string conexaoTecnico, Guid sessaoId, string? ip, CancellationToken cancellationToken)
    {
        var sessao = await ObterDoTecnicoAsync(usuarioId, conexaoTecnico, sessaoId, cancellationToken);
        if (!sessao.Status.EmAndamento())
        {
            return;
        }

        sessao.EncerradaPorId = usuarioId;
        await FinalizarAsync(sessao, StatusSessaoRemota.Encerrada, "Encerrada pelo técnico.", ip, cancellationToken);
        await AvisarAgenteEncerramentoAsync(sessao, cancellationToken);
    }

    public async Task<ResultadoPaginado<SessaoRemotaResponse>> ListarAsync(Guid dispositivoId, PaginacaoQuery paginacao, CancellationToken cancellationToken)
    {
        _ = await dispositivos.ObterPorIdAsync(dispositivoId, cancellationToken)
            ?? throw new RecursoNaoEncontradoException($"Dispositivo {dispositivoId} não encontrado.");

        return (await sessoes.ListarAsync(dispositivoId, paginacao, cancellationToken)).Map(SessaoRemotaResponse.FromEntity);
    }

    public async Task EncerrarNaoAssistidasDoUsuarioAsync(int usuarioId, string mensagem, string? ip, CancellationToken cancellationToken)
    {
        foreach (var sessao in await sessoes.ListarNaoAssistidasEmAndamentoAsync(usuarioId, cancellationToken))
        {
            await FinalizarAsync(sessao, StatusSessaoRemota.Encerrada, mensagem, ip, cancellationToken);
            await AvisarAgenteEncerramentoAsync(sessao, cancellationToken);
            logger.LogWarning("Sessão remota não assistida {SessaoId} encerrada: permissão do usuário {UsuarioId} retirada.", sessao.Id, usuarioId);
        }
    }

    // ---------- Agente ----------

    public async Task AtualizarPeloAgenteAsync(Guid dispositivoId, AtualizacaoSessaoAgente atualizacao, CancellationToken cancellationToken)
    {
        if (!StatusDoAgente.TryGetValue(atualizacao.Status.ToUpperInvariant(), out var novo))
        {
            throw new HubException("Status de sessão inválido.");
        }

        var sessao = await ObterDoAgenteAsync(dispositivoId, atualizacao.SessaoId!.Value, cancellationToken);

        // "Só ver" na barra: a sessão continua ATIVA, sem controle. Só vale uma vez e só se o controle foi pedido.
        if (atualizacao.ControleRetirado)
        {
            await RetirarControleAsync(sessao, novo, cancellationToken);
            return;
        }

        if (!sessao.Status.EmAndamento() || (novo.EmAndamento() && novo <= sessao.Status))
        {
            return; // já terminou, ou aviso fora de ordem
        }

        if (!string.IsNullOrWhiteSpace(atualizacao.UsuarioLocal))
        {
            sessao.UsuarioLocal = atualizacao.UsuarioLocal.Trim();
        }

        var agora = timeProvider.GetUtcNow();
        var local = sessao.UsuarioLocal ?? "o usuário do computador";
        switch (novo)
        {
            case StatusSessaoRemota.AguardandoAceite:
                sessao.Status = novo;
                await sessoes.SalvarAlteracoesAsync(cancellationToken);
                break;

            case StatusSessaoRemota.Conectando when sessao.Modo == ModoSessaoRemota.NaoAssistido:
                sessao.Status = novo; // ninguém aceitou: AceitaEm fica vazio
                await sessoes.SalvarAlteracoesAsync(cancellationToken);
                await auditoria.RegistrarAsync(AcoesAuditoria.SessaoRemotaIniciadaSemAceite,
                    $"Acesso remoto NÃO ASSISTIDO ({DescreverModo(sessao)}) de {sessao.Usuario.Nome} a '{sessao.Dispositivo.Hostname}' iniciado sem pergunta. Na tela: {local}.",
                    null, sessao.DispositivoId, null, cancellationToken);
                break;

            case StatusSessaoRemota.Conectando:
                sessao.Status = novo;
                sessao.AceitaEm = agora;
                await sessoes.SalvarAlteracoesAsync(cancellationToken);
                await auditoria.RegistrarAsync(AcoesAuditoria.SessaoRemotaAceita,
                    $"Acesso remoto ({DescreverModo(sessao)}) de {sessao.Usuario.Nome} a '{sessao.Dispositivo.Hostname}' permitido por {local}.",
                    null, sessao.DispositivoId, null, cancellationToken);
                break;

            case StatusSessaoRemota.Ativa:
                sessao.Status = novo;
                sessao.IniciadaEm = agora;
                await sessoes.SalvarAlteracoesAsync(cancellationToken);
                break;

            default:
                await FinalizarAsync(sessao, novo, LimparMensagem(atualizacao.Mensagem), null, cancellationToken);
                return; // FinalizarAsync já avisou o técnico
        }

        await AvisarTecnicoAsync(sessao, cancellationToken);
    }

    public async Task EnviarSinalDoAgenteAsync(Guid dispositivoId, SinalSessaoRequest sinal, CancellationToken cancellationToken)
    {
        if (sinal.Tipo is not (TiposSinal.Oferta or TiposSinal.Candidato))
        {
            throw new HubException("O agente só envia 'offer' ou 'candidate'.");
        }

        var sessao = await ObterDoAgenteAsync(dispositivoId, sinal.SessaoId!.Value, cancellationToken);
        if (!sessao.Status.EmAndamento() || sessao.ConexaoTecnicoId is null)
        {
            return;
        }

        await hubTecnicos.Clients.Client(sessao.ConexaoTecnicoId).SendAsync(MensagemSinal,
            new SinalParaTecnico(sessao.Id, sinal.Tipo, sinal.Sdp, sinal.Candidato, sinal.SdpMid, sinal.SdpMLineIndex), cancellationToken);
    }

    // ---------- Quedas ----------

    public async Task InterromperDaConexaoAsync(string conexaoId, CancellationToken cancellationToken)
    {
        var abertas = await sessoes.ListarEmAndamentoDaConexaoAsync(conexaoId, cancellationToken);
        foreach (var sessao in abertas)
        {
            var doAgente = sessao.ConexaoAgenteId == conexaoId;
            await FinalizarAsync(sessao, StatusSessaoRemota.Interrompida,
                doAgente ? "A conexão com o computador caiu." : "O técnico fechou a tela ou perdeu a conexão.", null, cancellationToken);
            if (!doAgente)
            {
                await AvisarAgenteEncerramentoAsync(sessao, cancellationToken);
            }
        }

        if (abertas.Count > 0)
        {
            logger.LogWarning("{Quantidade} sessão(ões) remota(s) interrompida(s) pela queda da conexão {ConexaoId}.", abertas.Count, conexaoId);
        }
    }

    // ---------- Apoio ----------

    private async Task RetirarControleAsync(SessaoRemota sessao, StatusSessaoRemota informado, CancellationToken cancellationToken)
    {
        if (informado != StatusSessaoRemota.Ativa || sessao.Status != StatusSessaoRemota.Ativa
            || !sessao.Controle || sessao.ControleRetiradoEm is not null)
        {
            return; // sem controle para tirar, ou aviso repetido/fora de hora
        }

        sessao.ControleRetiradoEm = timeProvider.GetUtcNow();
        await sessoes.SalvarAlteracoesAsync(cancellationToken);
        await auditoria.RegistrarAsync(AcoesAuditoria.SessaoRemotaControleRetirado,
            $"{sessao.UsuarioLocal ?? "O usuário do computador"} clicou \"Só ver\": {sessao.Usuario.Nome} continua vendo '{sessao.Dispositivo.Hostname}', sem mouse e teclado.",
            null, sessao.DispositivoId, null, cancellationToken);
        await AvisarTecnicoAsync(sessao, cancellationToken);
    }

    private static string DescreverModo(SessaoRemota sessao) => sessao.Controle ? "ver e controlar" : "só ver";

    /// <summary>
    /// Confere a sessão do Windows escolhida contra a lista que o agente informou (Parte 4c). O agente confere de
    /// novo: a lista pode ter mudado entre a tela e o pedido.
    /// </summary>
    private SessaoWindowsAgente? EscolherSessaoWindows(Guid dispositivoId, int? escolhida)
    {
        if (escolhida is null)
        {
            return null;
        }

        var sessao = conexoes.SessoesDe(dispositivoId).FirstOrDefault(s => s.Id == escolhida)
            ?? throw new RegraNegocioException(
                $"A sessão {escolhida} do Windows não existe mais neste computador. Atualize a tela e escolha de novo.");
        if (sessao.Estado != EstadosSessaoWindows.Ativa)
        {
            throw new RegraNegocioException(
                $"A sessão de {sessao.Usuario ?? "(sem usuário)"} está desconectada: não há tela para transmitir nem quem responda.");
        }

        return sessao;
    }

    private static string DescreverSessaoWindows(SessaoWindowsAgente? sessao) => sessao is null
        ? string.Empty
        : $" (sessão {sessao.Id} do Windows, {sessao.Tipo}{(sessao.Usuario is null ? string.Empty : ", " + sessao.Usuario)})";

    private static string DescreverTipo(SessaoRemota sessao) => sessao.Modo == ModoSessaoRemota.NaoAssistido ? "NÃO ASSISTIDO" : "assistido";

    /// <summary>
    /// Freio contra pedidos repetidos (ADR-021), contado no histórico de sessões: vale mesmo depois de a API reiniciar.
    /// Só conta pedido que virou sessão (os recusados antes, como computador offline, não abrem janela na tela).
    /// </summary>
    private async Task VerificarLimiteDePedidosAsync(Usuario usuario, Guid dispositivoId, CancellationToken cancellationToken)
    {
        var limites = opcoes.Value.LimitePedidos;
        var agora = timeProvider.GetUtcNow();
        var pedidos = await sessoes.ListarPedidosDoTecnicoAsync(
            usuario.Id, LimitePedidosAcessoRemoto.LerDesde(agora, limites), cancellationToken);

        if (LimitePedidosAcessoRemoto.Verificar(pedidos, dispositivoId, agora, limites) is { } bloqueio)
        {
            logger.LogWarning(
                "Pedido de acesso remoto barrado pelo limite: técnico {UsuarioId}, dispositivo {DispositivoId}, espera {Espera}.",
                usuario.Id, dispositivoId, bloqueio.Espera);
            throw new MuitosPedidosException(bloqueio.Mensagem);
        }
    }

    private async Task<Usuario> ObterTecnicoAsync(int usuarioId, CancellationToken cancellationToken)
    {
        var usuario = await usuarios.ObterPorIdAsync(usuarioId, cancellationToken);
        return usuario is { Ativo: true, Perfil: PerfilUsuario.Admin or PerfilUsuario.Tecnico }
            ? usuario
            : throw new AcessoNegadoException("Somente ADMIN ou TECNICO ativos podem pedir acesso remoto.");
    }

    /// <summary>Só o técnico que pediu, pela mesma conexão, mexe na sessão (outra aba ou outro técnico não).</summary>
    private async Task<SessaoRemota> ObterDoTecnicoAsync(int usuarioId, string conexaoTecnico, Guid sessaoId, CancellationToken cancellationToken)
    {
        var sessao = await sessoes.ObterAsync(sessaoId, cancellationToken);
        return sessao is not null && sessao.UsuarioId == usuarioId && sessao.ConexaoTecnicoId == conexaoTecnico
            ? sessao
            : throw new RecursoNaoEncontradoException("Sessão de acesso remoto não encontrada.");
    }

    /// <summary>Um agente só mexe nas sessões do próprio dispositivo (o ID vem do token, nunca da mensagem).</summary>
    private async Task<SessaoRemota> ObterDoAgenteAsync(Guid dispositivoId, Guid sessaoId, CancellationToken cancellationToken)
    {
        var sessao = await sessoes.ObterAsync(sessaoId, cancellationToken);
        return sessao is not null && sessao.DispositivoId == dispositivoId
            ? sessao
            : throw new HubException("Sessão desconhecida.");
    }

    /// <summary>
    /// Sessão "em andamento" que ninguém mais acompanha (agente desconectado, ou pedido sem nenhuma resposta além do
    /// limite): é dada como interrompida para o computador aceitar novos pedidos. Devolve true se expirou.
    /// </summary>
    private async Task<bool> ExpirarSeAbandonadaAsync(SessaoRemota sessao, CancellationToken cancellationToken)
    {
        var agenteSumiu = sessao.ConexaoAgenteId is null || !conexoes.EstaConectada(sessao.DispositivoId, sessao.ConexaoAgenteId);
        var semResposta = sessao.Status is StatusSessaoRemota.Solicitada or StatusSessaoRemota.AguardandoAceite
            && timeProvider.GetUtcNow() - sessao.SolicitadaEm > LimitesSessaoRemota.LimitePendente;
        if (!agenteSumiu && !semResposta)
        {
            return false;
        }

        await FinalizarAsync(sessao, StatusSessaoRemota.Interrompida, "O computador parou de responder durante a sessão.", null, cancellationToken);
        if (!agenteSumiu)
        {
            await AvisarAgenteEncerramentoAsync(sessao, cancellationToken);
        }
        return true;
    }

    private async Task FinalizarAsync(SessaoRemota sessao, StatusSessaoRemota status, string? mensagem, string? ip, CancellationToken cancellationToken)
    {
        var agora = timeProvider.GetUtcNow();
        sessao.Status = status;
        sessao.Mensagem = mensagem;
        sessao.EncerradaEm = agora;
        await sessoes.SalvarAlteracoesAsync(cancellationToken);

        var duracao = sessao.IniciadaEm is { } inicio ? $" Duração do vídeo: {Duracao(agora - inicio)}." : string.Empty;
        await auditoria.RegistrarAsync(
            status == StatusSessaoRemota.Recusada ? AcoesAuditoria.SessaoRemotaRecusada : AcoesAuditoria.SessaoRemotaEncerrada,
            $"Acesso remoto de {sessao.Usuario.Nome} a '{sessao.Dispositivo.Hostname}': {status.ToApiString()}. {mensagem}{duracao}".TrimEnd(),
            sessao.EncerradaPorId, sessao.DispositivoId, ip, cancellationToken);

        await AvisarTecnicoAsync(sessao, cancellationToken);
    }

    private async Task AvisarTecnicoAsync(SessaoRemota sessao, CancellationToken cancellationToken)
    {
        if (sessao.ConexaoTecnicoId is { } conexao)
        {
            if (sessao.EncerradaPorId is { } id && sessao.EncerradaPor is null)
            {
                sessao.EncerradaPor = await usuarios.ObterPorIdAsync(id, cancellationToken);
            }
            await hubTecnicos.Clients.Client(conexao).SendAsync(MensagemSessaoAtualizada, SessaoRemotaResponse.FromEntity(sessao), cancellationToken);
        }
    }

    private async Task AvisarAgenteEncerramentoAsync(SessaoRemota sessao, CancellationToken cancellationToken)
    {
        if (sessao.ConexaoAgenteId is { } conexao && conexoes.EstaConectada(sessao.DispositivoId, conexao))
        {
            await hubAgentes.Clients.Client(conexao).SendAsync(MensagemEncerrarSessao, sessao.Id, cancellationToken);
        }
    }

    private static string? LimparMensagem(string? mensagem) =>
        string.IsNullOrWhiteSpace(mensagem) ? null : Resumir(mensagem.Trim(), 500);

    private static string Duracao(TimeSpan d) => d.TotalHours >= 1 ? $"{(int)d.TotalHours} h {d.Minutes} min" : $"{d.Minutes} min {d.Seconds} s";

    private static string Resumir(string texto, int maximo) =>
        texto.Length > maximo ? texto[..(maximo - 1)] + "…" : texto;
}
