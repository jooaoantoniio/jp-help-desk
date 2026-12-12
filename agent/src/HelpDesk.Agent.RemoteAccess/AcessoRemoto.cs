using System.Threading.Channels;
using System.Text;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Sistema;
using HelpDesk.Agent.SessionHelper.Ipc;
using Microsoft.Extensions.Logging;

namespace HelpDesk.Agent.RemoteAccess;

/// <summary>
/// Acesso remoto no agente (Fase 4 — ADR-015 a ADR-018). Para cada pedido do servidor:
/// <list type="number">
/// <item>sem usuário na tela → recusa (exceto não assistido como SYSTEM: a tela de login, ADR-018 4b);</item>
/// <item>assistido: pergunta "Permitir/Negar" ao usuário; sem resposta em 60 s → negado. <b>Nada é capturado antes do
/// "Sim".</b> Não assistido: só com a trava local liberada nesta máquina (o servidor não liga), sem pergunta;</item>
/// <item>abre o helper na sessão do usuário (pipe protegido, PID conferido); o helper mostra a barra com o nome do
/// técnico antes do primeiro quadro;</item>
/// <item>oferece o vídeo H.264 por WebRTC ao navegador do técnico (sinalização pelo hub);</item>
/// <item>se o pedido (e o "Sim") foi para "ver e controlar": repassa mouse e teclado do canal de dados ao helper,
/// validados, limitados e em ordem, até o usuário clicar "Só ver" (ADR-017);</item>
/// <item>repassa os quadros do helper até alguém encerrar: técnico, usuário (barra), navegador, falha ou queda do canal
/// com o servidor.</item>
/// </list>
/// Uma sessão por vez. Cada etapa fica no log local (e no Visualizador de Eventos, como serviço).
/// </summary>
public sealed class AcessoRemoto(
    IAmbienteSessao ambiente,
    TravaAcessoNaoAssistido travaNaoAssistido,
    ILancadorHelper lancador,
    ICtrlAltDel ctrlAltDel,
    Func<SessaoRemotaAgente, IConexaoVideo> criarConexao,
    TimeProvider tempo,
    ILogger<AcessoRemoto> logger) : IAcessoRemoto
{
    public static readonly TimeSpan LimiteAceite = TimeSpan.FromSeconds(LimitesSessaoRemota.SegundosAceite);

    /// <summary>Do envio da oferta até a conexão de vídeo ficar pronta.</summary>
    internal static TimeSpan LimiteConexao { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Para o helper conectar ao pipe e se apresentar.</summary>
    internal static TimeSpan LimiteHelper { get; set; } = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan EsperaSaidaHelper = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan EsperaEncerramento = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LimiteAvisoServidor = TimeSpan.FromSeconds(15);

    /// <summary>Intervalo mínimo entre dois Ctrl+Alt+Del (um clique repetido não abre a tela várias vezes).</summary>
    internal static readonly TimeSpan IntervaloCtrlAltDel = TimeSpan.FromSeconds(2);

    /// <summary>Como a tela de login aparece em "usuário local" (histórico e auditoria).</summary>
    public const string TelaDeLogin = "(tela de login: ninguém conectado)";

    private readonly Lock _trava = new();
    private Sessao? _atual;

    private sealed class Sessao(Guid id, CancellationToken conexao)
    {
        public Guid Id { get; } = id;
        public CancellationTokenSource Cancelamento { get; } = CancellationTokenSource.CreateLinkedTokenSource(conexao);
        public Task Tarefa { get; set; } = Task.CompletedTask;
        public IConexaoVideo? Video { get; set; }
        public volatile bool EncerradaPeloTecnico;
    }

    private enum FimHelper
    {
        Usuario,
        HelperSaiu,
    }

    public void Receber(SessaoRemotaAgente sessao, ICanalSessoes canal, CancellationToken conexao)
    {
        lock (_trava)
        {
            if (_atual is { Tarefa.IsCompleted: false })
            {
                logger.LogWarning("Pedido de acesso remoto {SessaoId} recusado: outra sessão em andamento.", sessao.SessaoId);
                _ = AvisarAsync(canal, new AtualizacaoSessaoAgente(sessao.SessaoId, StatusSessaoAgente.Recusada,
                    "Já existe uma sessão de acesso remoto em andamento neste computador.", null), conexao);
                return;
            }

            var atual = new Sessao(sessao.SessaoId, conexao);
            atual.Tarefa = Task.Run(() => ExecutarAsync(sessao, atual, canal, conexao), CancellationToken.None);
            _atual = atual;
        }
    }

    public void ReceberSinal(SinalSessaoRemota sinal)
    {
        IConexaoVideo? video;
        Sessao? sessao;
        lock (_trava)
        {
            sessao = _atual is { } a && a.Id == sinal.SessaoId && !a.Tarefa.IsCompleted ? a : null;
            video = sessao?.Video;
        }

        if (sessao is null || video is null)
        {
            logger.LogDebug("Sinal {Tipo} para a sessão {SessaoId}, que não está aberta: ignorado.", sinal.Tipo, sinal.SessaoId);
            return;
        }

        try
        {
            switch (sinal.Tipo)
            {
                case TiposSinal.Resposta when !string.IsNullOrEmpty(sinal.Sdp):
                    video.AplicarResposta(sinal.Sdp);
                    break;
                case TiposSinal.Candidato:
                    video.AdicionarCandidato(sinal.Candidato ?? string.Empty, sinal.SdpMid, sinal.SdpMLineIndex);
                    break;
                default:
                    logger.LogWarning("Sinal inesperado na sessão {SessaoId}: {Tipo}.", sinal.SessaoId, sinal.Tipo);
                    break;
            }
        }
        catch (Exception e)
        {
            // Resposta inválida: sem vídeo possível, a sessão acaba (o motivo aparece pelo limite de conexão).
            logger.LogWarning("Sinal {Tipo} da sessão {SessaoId} recusado: {Erro}", sinal.Tipo, sinal.SessaoId, e.Message);
            sessao.Cancelamento.Cancel();
        }
    }

    public void Encerrar(Guid sessaoId)
    {
        lock (_trava)
        {
            if (_atual is { } atual && atual.Id == sessaoId && !atual.Tarefa.IsCompleted)
            {
                logger.LogInformation("Acesso remoto {SessaoId} encerrado pelo técnico.", sessaoId);
                atual.EncerradaPeloTecnico = true;
                atual.Cancelamento.Cancel();
            }
        }
    }

    public async Task AguardarAsync()
    {
        Task? tarefa;
        lock (_trava)
        {
            tarefa = _atual?.Tarefa;
        }

        if (tarefa is not null)
        {
            try
            {
                await tarefa.WaitAsync(EsperaEncerramento);
            }
            catch (TimeoutException)
            {
                logger.LogWarning("A sessão de acesso remoto não terminou em {Segundos} s após o encerramento.", EsperaEncerramento.TotalSeconds);
            }
        }
    }

    // ---------- Sessão ----------

    private async Task ExecutarAsync(SessaoRemotaAgente pedido, Sessao sessao, ICanalSessoes canal, CancellationToken conexao)
    {
        var ct = sessao.Cancelamento.Token;
        string? usuarioLocal = null;
        var final = new AtualizacaoSessaoAgente(pedido.SessaoId, StatusSessaoAgente.Falhou, "A sessão terminou sem motivo registrado.", null);

        try
        {
            // Defesa em profundidade: o servidor já conferiu a permissão do técnico; a trava é decisão desta máquina.
            if (pedido.NaoAssistido && !travaNaoAssistido.Liberado())
            {
                final = final with
                {
                    Status = StatusSessaoAgente.Recusada,
                    Mensagem = "O acesso não assistido está bloqueado neste computador (trava local). Peça o acesso com o aceite do usuário."
                };
                logger.LogWarning("Acesso remoto não assistido {SessaoId} de {Tecnico} recusado: trava local bloqueada.", pedido.SessaoId, pedido.NomeTecnico);
                return;
            }

            var (usuario, recusa) = EscolherSessao(pedido);
            if (recusa is not null)
            {
                final = final with { Status = StatusSessaoAgente.Recusada, Mensagem = recusa };
                logger.LogWarning("Acesso remoto {SessaoId} de {Tecnico} recusado: {Motivo}", pedido.SessaoId, pedido.NomeTecnico, recusa);
                return;
            }

            if (usuario is null)
            {
                final = final with
                {
                    Status = StatusSessaoAgente.Recusada,
                    Mensagem = pedido.NaoAssistido
                        ? "Nenhum usuário está conectado à tela deste computador, e a tela de login só é alcançada com o agente instalado como serviço."
                        : "Nenhum usuário está conectado à tela deste computador."
                };
                logger.LogWarning("Acesso remoto {SessaoId} de {Tecnico} recusado: ninguém na tela.", pedido.SessaoId, pedido.NomeTecnico);
                return;
            }

            usuarioLocal = usuario.Usuario;
            final = final with { UsuarioLocal = usuarioLocal };
            if (pedido.NaoAssistido)
            {
                logger.LogWarning("Acesso remoto NÃO ASSISTIDO {SessaoId}: {Tecnico} vai {Modo} a tela de {Usuario} sem pergunta (trava local liberada). Motivo: {Motivo}",
                    pedido.SessaoId, pedido.NomeTecnico, pedido.Controle ? "ver e controlar" : "ver", usuarioLocal, pedido.Motivo);
                await AvisarAsync(canal, final with { Status = StatusSessaoAgente.Conectando, Mensagem = null }, ct);
                final = await TransmitirAsync(pedido, sessao, usuario.SessaoId, canal, final, ct);
                return;
            }

            await AvisarAsync(canal, final with { Status = StatusSessaoAgente.AguardandoAceite, Mensagem = null }, ct);
            logger.LogInformation("Acesso remoto {SessaoId}: {Tecnico} pediu para {Modo} a tela; perguntando a {Usuario}. Motivo: {Motivo}",
                pedido.SessaoId, pedido.NomeTecnico, pedido.Controle ? "ver e controlar" : "ver", usuarioLocal, pedido.Motivo);

            var resposta = await ambiente.PerguntarAsync(usuario.SessaoId, "JP Help Desk — acesso remoto", TextoPedido(pedido), LimiteAceite, ct)
                .WaitAsync(ct);
            if (resposta != RespostaAceite.Permitido)
            {
                final = final with
                {
                    Status = StatusSessaoAgente.Recusada,
                    Mensagem = resposta == RespostaAceite.Negado
                        ? $"{usuarioLocal} negou o acesso."
                        : $"{usuarioLocal} não respondeu em {LimiteAceite.TotalSeconds:0} s; o pedido foi negado."
                };
                logger.LogInformation("Acesso remoto {SessaoId}: {Resposta} por {Usuario}.", pedido.SessaoId, resposta, usuarioLocal);
                return;
            }

            logger.LogInformation("Acesso remoto {SessaoId}: permitido por {Usuario}.", pedido.SessaoId, usuarioLocal);
            await AvisarAsync(canal, final with { Status = StatusSessaoAgente.Conectando, Mensagem = null }, ct);
            final = await TransmitirAsync(pedido, sessao, usuario.SessaoId, canal, final, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            final = sessao.EncerradaPeloTecnico
                ? final with { Status = StatusSessaoAgente.Encerrada, Mensagem = "Encerrada pelo técnico." }
                : final with { Status = StatusSessaoAgente.Encerrada, Mensagem = "A conexão com o servidor caiu." };
        }
        catch (Exception e)
        {
            logger.LogError(e, "Falha na sessão de acesso remoto {SessaoId}.", pedido.SessaoId);
            final = final with { Status = StatusSessaoAgente.Falhou, Mensagem = Resumir(e.Message) };
        }
        finally
        {
            logger.LogInformation("Acesso remoto {SessaoId} terminou: {Status} — {Mensagem}", pedido.SessaoId, final.Status, final.Mensagem);
            await AvisarAsync(canal, final, conexao);
            lock (_trava)
            {
                sessao.Video = null;
            }
        }
    }

    public IReadOnlyList<SessaoWindowsAgente> Sessoes() => ambiente.Sessoes();

    /// <summary>
    /// Em que sessão do Windows abrir (ADR-018, 4c). Escolhida pelo técnico: precisa existir, estar com tela e ser
    /// alcançável (outra sessão só como SYSTEM). Sem escolha: a tela física; sem ninguém nela, a única sessão com usuário,
    /// se houver só uma. A tela de login (sem usuário) só no não assistido e só como SYSTEM.
    /// </summary>
    /// <returns>A sessão, ou o motivo da recusa; (null, null) = ninguém na tela.</returns>
    internal (SessaoUsuario? Sessao, string? Recusa) EscolherSessao(SessaoRemotaAgente pedido)
    {
        var loginPermitido = pedido.NaoAssistido && lancador.AlcancaTelaSegura;
        if (pedido.SessaoWindows is { } id)
        {
            var escolhida = ambiente.Sessoes().FirstOrDefault(s => s.Id == id);
            if (escolhida is null)
            {
                return (null, $"A sessão {id} do Windows não existe mais neste computador. Atualize a lista e escolha de novo.");
            }
            if (escolhida.Estado != EstadosSessaoWindows.Ativa)
            {
                return (null, $"A sessão de {escolhida.Usuario ?? "ninguém"} está desconectada: não há tela para transmitir nem quem responda.");
            }
            if (!lancador.AlcancaSessao(id))
            {
                return (null, "Outra sessão do Windows só é alcançada com o agente instalado como serviço.");
            }
            if (escolhida.Usuario is null)
            {
                return loginPermitido
                    ? (new SessaoUsuario(id, TelaDeLogin), null)
                    : (null, "Nessa sessão ninguém está conectado (tela de login): só o acesso não assistido, com o agente instalado, a alcança.");
            }
            return (new SessaoUsuario(id, escolhida.Usuario), null);
        }

        if (ambiente.SessaoAtiva() is { } fisica)
        {
            return (fisica, null);
        }

        // Ninguém na tela física: com uma única sessão com usuário (ex.: servidor só com RDP), é ela.
        var comUsuario = ambiente.Sessoes().Where(s => s.Usuario is not null && s.Estado == EstadosSessaoWindows.Ativa).ToList();
        if (comUsuario.Count == 1 && lancador.AlcancaSessao(comUsuario[0].Id))
        {
            return (new SessaoUsuario(comUsuario[0].Id, comUsuario[0].Usuario!), null);
        }

        // Tela de login: sem pergunta — não há a quem perguntar — e só como SYSTEM, o único que vê a área de trabalho
        // segura. A barra aparece na tela de login do mesmo jeito.
        if (loginPermitido && ambiente.SessaoConsole() is { } console)
        {
            return (new SessaoUsuario(console, TelaDeLogin), null);
        }
        return comUsuario.Count > 1 ? (null, "Há mais de uma sessão do Windows com usuário: escolha qual acessar.") : (null, null);
    }

    private async Task<AtualizacaoSessaoAgente> TransmitirAsync(
        SessaoRemotaAgente pedido, Sessao sessao, int sessaoWindows, ICanalSessoes canal, AtualizacaoSessaoAgente final, CancellationToken ct)
    {
        var nomePipe = PipeHelper.NovoNome();
        await using var servidor = PipeHelper.CriarServidor(nomePipe);
        using var processo = lancador.Iniciar(sessaoWindows, nomePipe);
        try
        {
            await using var helper = await PipeHelper.AguardarHelperAsync(servidor, processo.Pid, LimiteHelper, ct);
            using (var espera = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                espera.CancelAfter(LimiteHelper);
                if (await helper.ReceberAsync(espera.Token) is not { Tipo: TipoMensagem.Ola })
                {
                    throw new InvalidOperationException("O helper não se apresentou.");
                }
            }

            await helper.EnviarAsync(TipoMensagem.Iniciar,
                JsonHelper.Serializar(ParametrosTransmissao.Padrao(pedido.NomeTecnico, pedido.Controle, pedido.NaoAssistido)), ct);

            using var video = criarConexao(pedido);
            var entrada = new EntradaSessao(pedido.Controle, tempo) { Console = ambiente.SessaoConsole() == sessaoWindows };
            // Termina sozinho com a sessão (cancelamento ou pipe fechado).
            _ = pedido.Controle ? RepassarEntradaAsync(helper, entrada, pedido, ct) : Task.CompletedTask;
            video.EntradaRecebida += texto => ReceberEntrada(entrada, texto, pedido.SessaoId);
            video.EntradaEncerrada += () => entrada.Fila.Writer.TryWrite(EventoEntrada.SoltarTudo());
            var conectada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var fechada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            video.EstadoAlterado += e =>
            {
                if (e == EstadoConexaoVideo.Conectada)
                {
                    conectada.TrySetResult();
                }
                else if (e == EstadoConexaoVideo.Encerrada)
                {
                    fechada.TrySetResult();
                }
            };
            video.CandidatoLocal += sinal => _ = EnviarSinalAsync(canal, sinal, ct);
            video.QuadroChavePedido += () => _ = PedirQuadroChaveAsync(helper, ct);

            lock (_trava)
            {
                sessao.Video = video;
            }

            var oferta = await video.CriarOfertaAsync();
            await canal.EnviarSinalAsync(new SinalSessaoRemota(pedido.SessaoId, TiposSinal.Oferta, oferta, null, null, null), ct);

            var aoRetirarControle = () =>
            {
                entrada.Ativo = false;
                logger.LogInformation("Acesso remoto {SessaoId}: {Usuario} clicou \"Só ver\"; mouse e teclado do técnico desligados.",
                    pedido.SessaoId, final.UsuarioLocal);
                _ = AvisarAsync(canal, final with
                {
                    Status = StatusSessaoAgente.Ativa,
                    Mensagem = $"{final.UsuarioLocal ?? "O usuário"} tirou o controle: o técnico continua só vendo.",
                    ControleRetirado = true
                }, ct);
            };
            string? erroHelper = null;
            var bombear = BombearAsync(helper, video, aoRetirarControle, erro => erroHelper = erro, ct);
            var limite = Task.Delay(LimiteConexao, tempo, ct);
            var primeira = await Task.WhenAny(conectada.Task, fechada.Task, bombear, limite);
            ct.ThrowIfCancellationRequested();

            if (primeira != conectada.Task)
            {
                return primeira == bombear
                    ? FimPeloHelper(final, await bombear, erroHelper)
                    : final with
                    {
                        Status = StatusSessaoAgente.Falhou,
                        Mensagem = $"A conexão de vídeo não foi estabelecida em {LimiteConexao.TotalSeconds:0} s (rede, firewall ou TURN)."
                    };
            }

            logger.LogInformation("Acesso remoto {SessaoId}: vídeo conectado.", pedido.SessaoId);
            await AvisarAsync(canal, final with { Status = StatusSessaoAgente.Ativa, Mensagem = null }, ct);

            var fim = await Task.WhenAny(fechada.Task, bombear, Task.Delay(Timeout.InfiniteTimeSpan, tempo, ct));
            ct.ThrowIfCancellationRequested();
            return fim == bombear
                ? FimPeloHelper(final, await bombear, erroHelper)
                : final with { Status = StatusSessaoAgente.Encerrada, Mensagem = "A conexão de vídeo foi encerrada pelo navegador." };
        }
        finally
        {
            await EncerrarHelperAsync(processo);
        }
    }

    /// <param name="erroHelper">Último erro que o helper informou (ex.: sem Media Foundation): vira o motivo da falha.</param>
    private static AtualizacaoSessaoAgente FimPeloHelper(AtualizacaoSessaoAgente final, FimHelper fim, string? erroHelper) => fim == FimHelper.Usuario
        ? final with { Status = StatusSessaoAgente.Encerrada, Mensagem = $"Encerrada por {final.UsuarioLocal ?? "usuário do computador"} na barra de acesso remoto." }
        : final with
        {
            Status = StatusSessaoAgente.Falhou,
            Mensagem = erroHelper is null ? "O processo de captura da tela terminou inesperadamente." : Resumir(erroHelper)
        };

    /// <summary>Quadros do helper → trilha de vídeo. Termina quando o helper sai ou o usuário encerra.</summary>
    private async Task<FimHelper> BombearAsync(CanalMensagens helper, IConexaoVideo video, Action aoRetirarControle, Action<string> aoErro, CancellationToken ct)
    {
        long? anterior = null;
        try
        {
            while (true)
            {
                var mensagem = await helper.ReceberAsync(ct);
                switch (mensagem?.Tipo)
                {
                    case null:
                        return FimHelper.HelperSaiu;
                    case TipoMensagem.EncerradoPeloUsuario:
                        return FimHelper.Usuario;
                    case TipoMensagem.ControleRetirado:
                        aoRetirarControle();
                        break;
                    case TipoMensagem.Erro:
                        var erro = Encoding.UTF8.GetString(mensagem.Value.Conteudo);
                        logger.LogWarning("Helper: {Erro}", erro);
                        aoErro(erro);
                        break;
                    case TipoMensagem.QuadroVideo:
                        var quadro = QuadroVideo.Ler(mensagem.Value.Conteudo);
                        video.EnviarQuadro(Duracao90kHz(anterior, quadro.Horario100ns), quadro.AnnexB.ToArray());
                        anterior = quadro.Horario100ns;
                        break;
                }
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or EndOfStreamException)
        {
            logger.LogWarning("Canal com o helper falhou: {Erro}", e.Message);
            return FimHelper.HelperSaiu;
        }
    }

    /// <summary>Mouse e teclado de uma sessão: liga/desliga, limite por segundo e fila (ordem garantida até o helper).</summary>
    private sealed class EntradaSessao(bool controle, TimeProvider tempo)
    {
        public volatile bool Ativo = controle;
        public LimiteEventos Limite { get; } = new(tempo);
        public Channel<EventoEntrada> Fila { get; } = Channel.CreateBounded<EventoEntrada>(
            new BoundedChannelOptions(512) { SingleReader = true, FullMode = BoundedChannelFullMode.DropWrite });
        public int Descartadas;
        public long? UltimoCtrlAltDel;
        /// <summary>A sessão é a da tela física (Ctrl+Alt+Del por SendSAS só vale nela).</summary>
        public bool Console { get; init; } = true;
    }

    /// <summary>Canal de dados → fila. Sem controle (nunca pedido ou retirado pelo usuário), tudo é ignorado.</summary>
    private void ReceberEntrada(EntradaSessao entrada, string texto, Guid sessaoId)
    {
        if (!entrada.Ativo)
        {
            return;
        }

        if (ProtocoloEntrada.Ler(texto) is not { } evento)
        {
            if (Interlocked.Increment(ref entrada.Descartadas) == 1)
            {
                logger.LogWarning("Acesso remoto {SessaoId}: mensagem de entrada fora do formato descartada.", sessaoId);
            }
            return;
        }

        // Soltar (tecla, botão ou tudo) passa sempre: descartar um "soltar" deixaria tecla presa na máquina.
        if (EhSoltura(evento) || entrada.Limite.Permitir())
        {
            entrada.Fila.Writer.TryWrite(evento);
        }
    }

    internal static bool EhSoltura(EventoEntrada e) =>
        e.Tipo == TipoEntrada.SoltarTudo || (e.Tipo is TipoEntrada.Tecla or TipoEntrada.Botao && !e.Pressionado);

    private async Task RepassarEntradaAsync(CanalMensagens helper, EntradaSessao entrada, SessaoRemotaAgente pedido, CancellationToken ct)
    {
        try
        {
            await foreach (var evento in entrada.Fila.Reader.ReadAllAsync(ct))
            {
                if (evento.Tipo == TipoEntrada.CtrlAltDel)
                {
                    // Na ordem da fila (depois das teclas anteriores), mas no serviço: o helper não pode gerá-lo.
                    if (entrada.Ativo)
                    {
                        EnviarCtrlAltDel(entrada, pedido);
                    }
                }
                else if (entrada.Ativo || evento.Tipo == TipoEntrada.SoltarTudo)
                {
                    await helper.EnviarAsync(TipoMensagem.Entrada, evento.Serializar(), ct);
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // Sessão terminando: o helper solta tudo ao sair.
        }
    }

    /// <summary>
    /// Ctrl+Alt+Del pedido pelo técnico: só com a trava do acesso não assistido liberada nesta máquina (a mesma que
    /// liga a política do Windows), no máximo um a cada <see cref="IntervaloCtrlAltDel"/>. Fica no log local.
    /// </summary>
    private void EnviarCtrlAltDel(EntradaSessao entrada, SessaoRemotaAgente pedido)
    {
        var agora = tempo.GetTimestamp();
        if (entrada.UltimoCtrlAltDel is { } ultimo && tempo.GetElapsedTime(ultimo, agora) < IntervaloCtrlAltDel)
        {
            return;
        }
        entrada.UltimoCtrlAltDel = agora;

        if (!entrada.Console)
        {
            logger.LogWarning("Acesso remoto {SessaoId}: Ctrl+Alt+Del de {Tecnico} ignorado (sessão de Área de Trabalho Remota: só vale na tela física).",
                pedido.SessaoId, pedido.NomeTecnico);
            return;
        }

        if (!travaNaoAssistido.Liberado())
        {
            logger.LogWarning("Acesso remoto {SessaoId}: Ctrl+Alt+Del de {Tecnico} recusado (trava do acesso não assistido bloqueada).",
                pedido.SessaoId, pedido.NomeTecnico);
            return;
        }

        if (ctrlAltDel.Enviar() is { } motivo)
        {
            logger.LogWarning("Acesso remoto {SessaoId}: Ctrl+Alt+Del de {Tecnico} não enviado: {Motivo}", pedido.SessaoId, pedido.NomeTecnico, motivo);
            return;
        }

        logger.LogWarning("Acesso remoto {SessaoId}: {Tecnico} enviou Ctrl+Alt+Del.", pedido.SessaoId, pedido.NomeTecnico);
    }

    /// <summary>Horário do helper (100 ns) → avanço do relógio RTP de vídeo (90 kHz). Primeiro quadro: 1/30 s.</summary>
    internal static uint Duracao90kHz(long? anterior, long atual) =>
        anterior is { } a && atual > a ? (uint)Math.Min((atual - a) * 9 / 1000, 90_000 * 10) : 3000;

    private async Task EncerrarHelperAsync(IProcessoHelper processo)
    {
        // Fechar o pipe (fim do "await using") já faz o helper parar; aqui só garante que ele saiu.
        try
        {
            using var espera = new CancellationTokenSource(EsperaSaidaHelper);
            await processo.AguardarSaidaAsync(espera.Token);
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("O helper (PID {Pid}) não saiu em {Segundos} s; encerrando à força.", processo.Pid, EsperaSaidaHelper.TotalSeconds);
            processo.Encerrar();
        }
    }

    private async Task PedirQuadroChaveAsync(CanalMensagens helper, CancellationToken ct)
    {
        try
        {
            await helper.EnviarAsync(TipoMensagem.PedirQuadroChave, ReadOnlyMemory<byte>.Empty, ct);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Sessão terminando.
        }
    }

    private async Task EnviarSinalAsync(ICanalSessoes canal, SinalSessaoRemota sinal, CancellationToken ct)
    {
        try
        {
            using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limite.CancelAfter(LimiteAvisoServidor);
            await canal.EnviarSinalAsync(sinal, limite.Token);
        }
        catch (Exception e)
        {
            logger.LogDebug("Candidato ICE não enviado: {Erro}", e.Message);
        }
    }

    private async Task AvisarAsync(ICanalSessoes canal, AtualizacaoSessaoAgente atualizacao, CancellationToken ct)
    {
        try
        {
            using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limite.CancelAfter(LimiteAvisoServidor);
            await canal.AtualizarAsync(atualizacao, limite.Token);
        }
        catch (Exception e) when (atualizacao.Status is StatusSessaoAgente.Recusada or StatusSessaoAgente.Encerrada or StatusSessaoAgente.Falhou)
        {
            // Aviso final sem canal: o servidor marca a sessão como interrompida quando a conexão cai.
            logger.LogWarning("Não foi possível informar o fim da sessão {SessaoId} ao servidor: {Erro}", atualizacao.SessaoId, e.Message);
        }
    }

    internal static string TextoPedido(SessaoRemotaAgente pedido) =>
        $"{Limitar(pedido.NomeTecnico, LimitesSessaoRemota.MaximoCaracteresNomeTecnico)} (suporte técnico) pede para " +
        (pedido.Controle ? "VER E CONTROLAR (mouse e teclado) este computador.\n\n" : "VER a tela deste computador.\n\n") +
        $"Motivo: {Limitar(pedido.Motivo, LimitesSessaoRemota.MaximoCaracteresMotivo)}\n\n" +
        (pedido.Controle
            ? "Durante o acesso, uma barra no alto da tela mostra quem está conectado, com \"Só ver\" (tira o controle) e \"Encerrar\".\n\n"
            : "Durante o acesso, uma barra no alto da tela mostra quem está conectado e tem o botão \"Encerrar\".\n\n") +
        $"Permitir o acesso? Sem resposta em {LimitesSessaoRemota.SegundosAceite} segundos, o pedido é negado.";

    private static string Limitar(string texto, int maximo) => texto.Length > maximo ? texto[..maximo] + "…" : texto;

    private static string Resumir(string texto) => texto.Length > 400 ? texto[..399] + "…" : texto;
}
