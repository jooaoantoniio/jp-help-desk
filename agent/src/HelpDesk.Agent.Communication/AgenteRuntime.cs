using HelpDesk.Agent.Core.Armazenamento;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Identidade;
using HelpDesk.Agent.Core.Sistema;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;

namespace HelpDesk.Agent.Communication;

/// <summary>Situação atual do agente (exposta para logs, testes e, no futuro, diagnóstico local).</summary>
public enum SituacaoAgente
{
    Iniciando,
    ConfiguracaoInvalida,
    Registrando,
    Conectando,
    Conectado,
    AguardandoReconexao,
    Revogado,
    Encerrado
}

/// <summary>
/// Como abrir as conexões. Produção: <see cref="TransportePadrao"/> (TLS validado pelo Windows).
/// Testes: servidor em memória.
/// </summary>
public interface ITransporteAgente
{
    HttpMessageHandler CriarHandler();
    void ConfigurarHub(HttpConnectionOptions opcoes);
}

public sealed class TransportePadrao : ITransporteAgente
{
    // Validação de certificado padrão do Windows — sem exceções: certificado inválido = não conecta.
    public HttpMessageHandler CriarHandler() => new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        ConnectTimeout = TimeSpan.FromSeconds(15)
    };

    public void ConfigurarHub(HttpConnectionOptions opcoes)
    {
    }
}

/// <summary>
/// Ciclo de vida do agente: configuração → identidade → registro → autenticação → canal WSS →
/// heartbeat → (queda) → reconexão com espera crescente. Nunca termina por erro: só por cancelamento
/// (parada do serviço). Revogado, fica parado aguardando reinstalação.
/// </summary>
public sealed class AgenteRuntime(
    OpcoesAgente opcoes,
    IFonteConfiguracao configuracao,
    IRepositorioEstado estado,
    IProvedorChave provedorChave,
    IInformacoesSistema sistema,
    IColetorInventario coletorInventario,
    TerminalRemoto terminal,
    TravaAcessoNaoAssistido travaNaoAssistido,
    IAcessoRemoto acessoRemoto,
    GerenciamentoRemoto gerenciamento,
    TransferenciaArquivos transferencia,
    FilaLogsRemotos filaLogs,
    FilaMetricas filaMetricas,
    ITransporteAgente transporte,
    TimeProvider tempo,
    ILogger<AgenteRuntime> logger)
{
    private static readonly TimeSpan TimeoutChamadaHub = TimeSpan.FromSeconds(15);

    /// <summary>Depois de uma falha no envio do inventário, nova tentativa (sem derrubar o canal).</summary>
    private static readonly TimeSpan EsperaAposFalhaInventario = TimeSpan.FromMinutes(5);

    private IChaveAgente? _chave;
    private List<LogAgenteEntrada> _lotePendente = [];
    private List<AmostraMetricasAgente> _metricasPendentes = [];
    private int _conexoesEstabelecidas;

    private DateTimeOffset _proximoInventario = DateTimeOffset.MinValue;
    private string? _resumoInventarioEnviado;
    private int _inventarioSolicitado;
    private int _inventariosEnviados;

    /// <summary>Vida da conexão atual: cancelada quando ela cai, encerra o comando do terminal em andamento.</summary>
    private CancellationTokenSource? _vidaConexao;

    /// <summary>Último estado da trava do terminal informado ao servidor (reenvia a identificação se mudar).</summary>
    private bool _terminalInformado;
    private bool _naoAssistidoInformado;
    private bool _gerenciamentoInformado;
    private bool _transferenciaInformada;
    /// <summary>Última lista de sessões do Windows informada (reenvia a identificação se mudar: login, logoff, RDP).</summary>
    private string _sessoesInformadas = string.Empty;

    public SituacaoAgente Situacao { get; private set; } = SituacaoAgente.Iniciando;
    public Guid? DispositivoId { get; private set; }

    /// <summary>Quantas vezes o canal foi aberto com sucesso (1 = primeira conexão; 2+ = reconexões).</summary>
    public int ConexoesEstabelecidas => Volatile.Read(ref _conexoesEstabelecidas);

    /// <summary>Quantos inventários o servidor já aceitou desde que o agente iniciou.</summary>
    public int InventariosEnviados => Volatile.Read(ref _inventariosEnviados);

    /// <summary>Disparado a cada mudança de situação.</summary>
    public event Action<SituacaoAgente>? SituacaoAlterada;

    public async Task ExecutarAsync(CancellationToken ct)
    {
        try
        {
            var servidor = await ObterServidorAsync(ct);
            using var http = new HttpClient(transporte.CriarHandler(), disposeHandler: true)
            {
                BaseAddress = servidor,
                Timeout = TimeSpan.FromSeconds(30)
            };
            var api = new ClienteApiAgente(http);

            _chave = provedorChave.ObterOuCriar();
            logger.LogInformation("Identidade carregada (chave {Escopo}).", opcoes.ChaveDeMaquina ? "da máquina" : "do usuário");

            var id = await GarantirRegistroAsync(api, servidor, ct);
            DispositivoId = id;

            await ManterConexaoAsync(api, servidor, id, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        finally
        {
            _chave?.Dispose();
            Mudar(SituacaoAgente.Encerrado);
        }
    }

    // ---------- Configuração ----------

    private async Task<Uri> ObterServidorAsync(CancellationToken ct)
    {
        while (true)
        {
            try
            {
                return ValidadorServidor.Validar(configuracao.Ler().ServidorUrl, opcoes.PermitirHttpLocal);
            }
            catch (ConfiguracaoInvalidaException e)
            {
                Mudar(SituacaoAgente.ConfiguracaoInvalida);
                logger.LogError("Configuração inválida: {Motivo} Nova leitura em {Minutos} min.", e.Message, opcoes.EsperaTokenRecusadoMinutos);
                await Task.Delay(TimeSpan.FromMinutes(opcoes.EsperaTokenRecusadoMinutos), tempo, ct);
            }
        }
    }

    // ---------- Registro ----------

    private async Task<Guid> GarantirRegistroAsync(ClienteApiAgente api, Uri servidor, CancellationToken ct)
    {
        var salvo = estado.Ler();
        if (salvo is not null)
        {
            if (salvo.ServidorUrl == servidor.ToString())
            {
                logger.LogInformation("Dispositivo já registrado: {DispositivoId}.", salvo.DispositivoId);
                return salvo.DispositivoId;
            }

            if (string.IsNullOrWhiteSpace(configuracao.Ler().TokenRegistro))
            {
                logger.LogWarning("O servidor configurado mudou ({Antigo} → {Novo}), mas não há token de instalação: mantendo o registro atual.",
                    salvo.ServidorUrl, servidor);
                return salvo.DispositivoId;
            }

            // Novo servidor com novo token: identidade nova (uma chave nunca é compartilhada entre servidores).
            logger.LogWarning("Servidor alterado de {Antigo} para {Novo}: registrando novamente com nova chave.", salvo.ServidorUrl, servidor);
            TrocarChave();
        }

        var tentativa = 0;
        while (true)
        {
            var token = configuracao.Ler().TokenRegistro;
            if (string.IsNullOrWhiteSpace(token))
            {
                Mudar(SituacaoAgente.ConfiguracaoInvalida);
                logger.LogError("Dispositivo não registrado e sem token de instalação em agent.json. Reinstale com um token. Nova leitura em {Minutos} min.",
                    opcoes.EsperaTokenRecusadoMinutos);
                await EsperarConfiguracaoAsync(ct);
                continue;
            }

            try
            {
                Mudar(SituacaoAgente.Registrando);
                var id = await api.RegistrarAsync(token.Trim(), _chave!, sistema.Obter(), ct);

                // Ordem importa: primeiro o estado, depois apagar o token.
                estado.Salvar(new EstadoAgente(id, servidor.ToString(), tempo.GetUtcNow()));
                configuracao.RemoverTokenRegistro();

                logger.LogInformation("Computador registrado no HelpDesk: {DispositivoId}. Token de instalação removido do disco.", id);
                return id;
            }
            catch (ChaveJaRegistradaException e)
            {
                logger.LogWarning("{Motivo} Gerando nova chave e registrando de novo.", e.Message);
                TrocarChave();
            }
            catch (RecusaServidorException e)
            {
                Mudar(SituacaoAgente.ConfiguracaoInvalida);
                logger.LogError("{Motivo} Nova tentativa em {Minutos} min.", e.Message, opcoes.EsperaTokenRecusadoMinutos);
                await EsperarConfiguracaoAsync(ct);
            }
            catch (Exception e) when (EhTransitoria(e, ct))
            {
                var atraso = Atraso(tentativa++);
                logger.LogWarning("Servidor indisponível para registro ({Erro}). Nova tentativa em {Segundos:F0} s.", e.Message, atraso.TotalSeconds);
                await Task.Delay(atraso, tempo, ct);
            }
        }
    }

    private void TrocarChave()
    {
        _chave?.Dispose();
        provedorChave.Excluir();
        _chave = provedorChave.ObterOuCriar();
        estado.Apagar();
    }

    private Task EsperarConfiguracaoAsync(CancellationToken ct) =>
        Task.Delay(TimeSpan.FromMinutes(opcoes.EsperaTokenRecusadoMinutos), tempo, ct);

    // ---------- Canal WSS ----------

    private async Task ManterConexaoAsync(ClienteApiAgente api, Uri servidor, Guid id, CancellationToken ct)
    {
        var tokens = new ProvedorTokenAcesso(api, id, () => _chave!, tempo);
        TaskCompletionSource<Exception?>? fechamento = null;

        await using var conexao = new HubConnectionBuilder()
            .WithUrl(new Uri(servidor, ProtocoloAgente.RotaHub), o =>
            {
                // Só WebSocket (o servidor também só aceita WebSocket). Com https:// vira wss://.
                o.Transports = HttpTransportType.WebSockets;
                o.SkipNegotiation = true;
                o.AccessTokenProvider = () => tokens.ObterAsync(ct)!;
                transporte.ConfigurarHub(o);
            })
            // Servidor manda keep-alive a cada 15 s: 30 s de silêncio = conexão morta (ex.: cabo/rede caiu).
            .WithServerTimeout(TimeSpan.FromSeconds(30))
            .WithKeepAliveInterval(TimeSpan.FromSeconds(15))
            .Build();

        conexao.Closed += erro =>
        {
            fechamento?.TrySetResult(erro);
            return Task.CompletedTask;
        };

        // Única mensagem que o servidor pode mandar nesta fase. Só liga uma marca: a coleta acontece no
        // loop abaixo, nunca dentro do callback do SignalR.
        conexao.On(ProtocoloAgente.MensagensServidor.SolicitarInventario, () =>
        {
            logger.LogInformation("Servidor pediu um inventário novo.");
            Interlocked.Exchange(ref _inventarioSolicitado, 1);
        });

        // Terminal remoto (Fase 3): o TerminalRemoto decide (trava local, limites) e executa em segundo plano.
        var canal = new CanalComandosHub(conexao);
        conexao.On<ComandoRemotoAgente>(ProtocoloAgente.MensagensServidor.ExecutarComando, comando =>
            terminal.Receber(comando, canal, Volatile.Read(ref _vidaConexao)?.Token ?? new CancellationToken(canceled: true)));
        conexao.On<Guid>(ProtocoloAgente.MensagensServidor.CancelarComando, terminal.Cancelar);

        // Acesso remoto (Fase 4): o pedido só vira vídeo depois do "Permitir" do usuário e com a barra na tela.
        var canalSessoes = new CanalSessoesHub(conexao);
        conexao.On<SessaoRemotaAgente>(ProtocoloAgente.MensagensServidor.IniciarSessaoRemota, sessao =>
            acessoRemoto.Receber(sessao, canalSessoes, Volatile.Read(ref _vidaConexao)?.Token ?? new CancellationToken(canceled: true)));
        conexao.On<SinalSessaoRemota>(ProtocoloAgente.MensagensServidor.SinalSessaoRemota, acessoRemoto.ReceberSinal);
        conexao.On<Guid>(ProtocoloAgente.MensagensServidor.EncerrarSessaoRemota, acessoRemoto.Encerrar);

        // Processos e serviços (Fase 5): o pedido volta na hora; a resposta vai por outro método do hub com o mesmo ID.
        var canalGerenciamento = new CanalGerenciamentoHub(conexao);
        conexao.On<PedidoListaAgente>(ProtocoloAgente.MensagensServidor.ListarProcessos, pedido =>
            gerenciamento.ReceberListaProcessos(pedido, canalGerenciamento, VidaConexao()));
        conexao.On<PedidoListaAgente>(ProtocoloAgente.MensagensServidor.ListarServicos, pedido =>
            gerenciamento.ReceberListaServicos(pedido, canalGerenciamento, VidaConexao()));
        conexao.On<AcaoGerenciamentoAgente>(ProtocoloAgente.MensagensServidor.ExecutarAcaoGerenciamento, acao =>
            gerenciamento.ReceberAcao(acao, canalGerenciamento, VidaConexao()));

        // Arquivos (Fase 5): mesmo modelo, um bloco por pedido.
        var canalArquivos = new CanalArquivosHub(conexao);
        conexao.On<PedidoArquivoAgente>(ProtocoloAgente.MensagensServidor.PedidoArquivo, pedido =>
            transferencia.Receber(pedido, canalArquivos, VidaConexao()));

        var falhasSeguidas = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            DateTimeOffset? conectadoEm = null;

            try
            {
                Mudar(SituacaoAgente.Conectando);
                fechamento = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
                Volatile.Write(ref _vidaConexao, CancellationTokenSource.CreateLinkedTokenSource(ct));
                await conexao.StartAsync(ct);

                conectadoEm = tempo.GetUtcNow();
                Interlocked.Increment(ref _conexoesEstabelecidas);
                Mudar(SituacaoAgente.Conectado);
                logger.LogInformation("Canal WSS conectado ({Servidor}).", servidor.Host);

                await InformarIdentificacaoAsync(conexao, ct);
                var motivo = await LoopConectadoAsync(conexao, fechamento.Task, api, tokens, ct);

                logger.LogWarning("Conexão com o servidor perdida: {Motivo}.", motivo?.Message ?? "encerrada pelo servidor");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception) when (tokens.Revogado)
            {
                await FicarRevogadoAsync(ct);
                return;
            }
            catch (Exception e)
            {
                tokens.Invalidar(); // o próximo início pede token novo
                logger.LogWarning("Falha no canal com o servidor: {Erro}", e.Message);
            }
            finally
            {
                // Sem canal, nenhum comando continua rodando (o servidor marca como interrompido).
                await EncerrarVidaConexaoAsync();

                if (conexao.State != HubConnectionState.Disconnected)
                {
                    await conexao.StopAsync(CancellationToken.None);
                }
            }

            // Conexão que durou mais de 1 min zera a contagem: uma queda isolada volta a esperar só 1 s.
            if (conectadoEm is not null && tempo.GetUtcNow() - conectadoEm > TimeSpan.FromMinutes(1))
            {
                falhasSeguidas = 0;
            }

            var atraso = Atraso(falhasSeguidas++);
            Mudar(SituacaoAgente.AguardandoReconexao);
            logger.LogInformation("Reconectando em {Segundos:F1} s (tentativa {Tentativa}).", atraso.TotalSeconds, falhasSeguidas);
            await Task.Delay(atraso, tempo, ct);
        }
    }

    /// <summary>Enquanto conectado: heartbeat, logs pendentes e inventário. Devolve o motivo da queda.</summary>
    private async Task<Exception?> LoopConectadoAsync(
        HubConnection conexao, Task<Exception?> fechamento, ClienteApiAgente api, ProvedorTokenAcesso tokens, CancellationToken ct)
    {
        var intervaloHeartbeat = TimeSpan.FromSeconds(opcoes.IntervaloHeartbeatSegundos);
        var proximoHeartbeat = tempo.GetUtcNow() + intervaloHeartbeat;
        using var relogio = new PeriodicTimer(TimeSpan.FromSeconds(2), tempo);

        while (true)
        {
            var tique = relogio.WaitForNextTickAsync(ct).AsTask();
            if (await Task.WhenAny(tique, fechamento) == fechamento)
            {
                return await fechamento;
            }

            await tique; // propaga cancelamento

            if (tempo.GetUtcNow() >= proximoHeartbeat)
            {
                await InvocarAsync<DateTimeOffset>(conexao, ProtocoloAgente.MetodosHub.Heartbeat, ct);
                proximoHeartbeat = tempo.GetUtcNow() + intervaloHeartbeat;

                // Trava alterada na máquina ("terminal-remoto" / "acesso-nao-assistido" habilitar/desabilitar): o painel acompanha.
                if (terminal.Liberado() != _terminalInformado || travaNaoAssistido.Liberado() != _naoAssistidoInformado
                    || gerenciamento.Liberado() != _gerenciamentoInformado
                    || transferencia.Liberado() != _transferenciaInformada
                    || Resumo(SessoesWindows()) != _sessoesInformadas)
                {
                    await InformarIdentificacaoAsync(conexao, ct);
                }
            }

            await EnviarLogsAsync(conexao, ct);
            await EnviarMetricasAsync(conexao, ct);
            await EnviarInventarioAsync(api, tokens, ct);
        }
    }

    /// <summary>
    /// Coleta quando chega a hora (primeira conexão e depois a cada <see cref="OpcoesAgente.IntervaloInventarioHoras"/>)
    /// ou quando o técnico pede. Na coleta periódica, só envia se algo mudou desde o último envio aceito.
    /// </summary>
    private async Task EnviarInventarioAsync(ClienteApiAgente api, ProvedorTokenAcesso tokens, CancellationToken ct)
    {
        var solicitado = Interlocked.Exchange(ref _inventarioSolicitado, 0) == 1;
        if (!solicitado && tempo.GetUtcNow() < _proximoInventario)
        {
            return;
        }

        try
        {
            var inventario = await Task.Run(coletorInventario.Coletar, ct);
            var resumo = ResumoInventario.Calcular(inventario);
            _proximoInventario = tempo.GetUtcNow() + TimeSpan.FromHours(opcoes.IntervaloInventarioHoras);

            if (!solicitado && resumo == _resumoInventarioEnviado)
            {
                logger.LogDebug("Inventário sem mudanças desde o último envio.");
                return;
            }

            var token = await tokens.ObterAsync(ct) ?? throw new FalhaTemporariaException("Sem token de acesso.");
            await api.EnviarInventarioAsync(token, inventario, ct);

            _resumoInventarioEnviado = resumo;
            Interlocked.Increment(ref _inventariosEnviados);
            logger.LogInformation("Inventário enviado ao servidor{Motivo}.", solicitado ? " (pedido do técnico)" : string.Empty);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            // Inventário é secundário: a falha não derruba o canal (heartbeat e logs seguem).
            _proximoInventario = tempo.GetUtcNow() + EsperaAposFalhaInventario;
            if (solicitado)
            {
                Interlocked.Exchange(ref _inventarioSolicitado, 1); // o pedido do técnico não se perde
            }

            logger.LogWarning("Falha ao enviar o inventário ({Erro}). Nova tentativa em {Minutos} min.",
                e.Message, EsperaAposFalhaInventario.TotalMinutes);
        }
    }

    private async Task EnviarLogsAsync(HubConnection conexao, CancellationToken ct)
    {
        if (_lotePendente.Count == 0)
        {
            _lotePendente = filaLogs.RetirarLote(ProtocoloAgente.MaximoLogsPorEnvio);
        }

        if (_lotePendente.Count > 0)
        {
            await InvocarAsync(conexao, ProtocoloAgente.MetodosHub.EnviarLogs, _lotePendente, ct);
            _lotePendente = []; // só descarta depois de o servidor confirmar
        }
    }

    /// <summary>Amostras do monitoramento, no mesmo esquema dos logs: o lote só sai da memória depois da confirmação.</summary>
    private async Task EnviarMetricasAsync(HubConnection conexao, CancellationToken ct)
    {
        if (_metricasPendentes.Count == 0)
        {
            _metricasPendentes = filaMetricas.RetirarLote(LimitesMetricas.MaximoPorEnvio);
        }

        if (_metricasPendentes.Count > 0)
        {
            await InvocarAsync(conexao, ProtocoloAgente.MetodosHub.EnviarMetricas, _metricasPendentes, ct);
            _metricasPendentes = [];
        }
    }

    private async Task InformarIdentificacaoAsync(HubConnection conexao, CancellationToken ct)
    {
        var liberado = terminal.Liberado();
        var naoAssistido = travaNaoAssistido.Liberado();
        var gerenciar = gerenciamento.Liberado();
        var transferir = transferencia.Liberado();
        var sessoes = SessoesWindows();
        await InvocarAsync(conexao, ProtocoloAgente.MetodosHub.AtualizarIdentificacao,
            sistema.Obter() with { TerminalRemoto = liberado, AcessoNaoAssistido = naoAssistido, Sessoes = sessoes, GerenciamentoRemoto = gerenciar,
                TransferenciaArquivos = transferir }, ct);
        _sessoesInformadas = Resumo(sessoes);
        if (liberado != _terminalInformado || ConexoesEstabelecidas == 1)
        {
            logger.LogInformation("Terminal remoto {Estado} neste computador.", liberado ? "liberado" : "não liberado");
        }

        if (naoAssistido != _naoAssistidoInformado || ConexoesEstabelecidas == 1)
        {
            logger.LogInformation("Acesso remoto não assistido {Estado} neste computador.", naoAssistido ? "liberado" : "não liberado");
        }

        if (gerenciar != _gerenciamentoInformado || ConexoesEstabelecidas == 1)
        {
            logger.LogInformation("Gerenciamento de processos e serviços {Estado} neste computador.", gerenciar ? "liberado" : "não liberado");
        }

        _terminalInformado = liberado;
        _naoAssistidoInformado = naoAssistido;
        if (transferir != _transferenciaInformada || ConexoesEstabelecidas == 1)
        {
            logger.LogInformation("Transferência de arquivos {Estado} neste computador.", transferir ? "liberada" : "não liberada");
        }

        _gerenciamentoInformado = gerenciar;
        _transferenciaInformada = transferir;
    }

    /// <summary>Sessões do Windows agora (falha na consulta = lista vazia: o servidor escolhe a tela física).</summary>
    private IReadOnlyList<SessaoWindowsAgente> SessoesWindows()
    {
        try
        {
            return [.. acessoRemoto.Sessoes().Take(LimitesSessaoRemota.MaximoSessoesWindows)];
        }
        catch (Exception e)
        {
            logger.LogWarning("Não foi possível listar as sessões do Windows: {Erro}", e.Message);
            return [];
        }
    }

    private static string Resumo(IReadOnlyList<SessaoWindowsAgente> sessoes) =>
        string.Join(";", sessoes.Select(s => $"{s.Id}|{s.Usuario}|{s.Tipo}|{s.Estado}"));

    private CancellationToken VidaConexao() =>
        Volatile.Read(ref _vidaConexao)?.Token ?? new CancellationToken(canceled: true);

    private async Task EncerrarVidaConexaoAsync()
    {
        var vida = Interlocked.Exchange(ref _vidaConexao, null);
        if (vida is null)
        {
            return;
        }

        await vida.CancelAsync();
        await terminal.AguardarAsync();
        await acessoRemoto.AguardarAsync();
        vida.Dispose();
    }

    private async Task FicarRevogadoAsync(CancellationToken ct)
    {
        Mudar(SituacaoAgente.Revogado);
        logger.LogCritical("Este computador foi revogado no HelpDesk. O agente não fará novas conexões; reinstale com um novo token.");

        // Fica parado (sem sair do serviço, para o Windows não ficar reiniciando-o em loop).
        await Task.Delay(Timeout.InfiniteTimeSpan, tempo, ct);
    }

    // ---------- Apoio ----------

    private static async Task InvocarAsync(HubConnection conexao, string metodo, object argumento, CancellationToken ct)
    {
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(TimeoutChamadaHub);
        await conexao.InvokeAsync(metodo, argumento, limite.Token);
    }

    private static async Task<T> InvocarAsync<T>(HubConnection conexao, string metodo, CancellationToken ct)
    {
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(TimeoutChamadaHub);
        return await conexao.InvokeAsync<T>(metodo, limite.Token);
    }

    private TimeSpan Atraso(int tentativa) =>
        PoliticaReconexao.Atraso(tentativa, opcoes.AtrasoInicialReconexaoSegundos, opcoes.AtrasoMaximoReconexaoSegundos);

    private static bool EhTransitoria(Exception e, CancellationToken ct) =>
        e is HttpRequestException or FalhaTemporariaException or System.Text.Json.JsonException
        || (e is TaskCanceledException && !ct.IsCancellationRequested); // timeout do HttpClient

    private void Mudar(SituacaoAgente nova)
    {
        if (Situacao == nova)
        {
            return;
        }

        Situacao = nova;
        SituacaoAlterada?.Invoke(nova);
    }
}

/// <summary>
/// Token de acesso ao hub: reaproveitado enquanto faltar mais de 2 min para expirar, renovado
/// (desafio-resposta) a cada nova conexão quando necessário.
/// </summary>
internal sealed class ProvedorTokenAcesso(ClienteApiAgente api, Guid dispositivoId, Func<IChaveAgente> chave, TimeProvider tempo)
{
    private static readonly TimeSpan Margem = TimeSpan.FromMinutes(2);

    private string? _token;
    private DateTimeOffset _expiraEm;

    public bool Revogado { get; private set; }

    public async Task<string?> ObterAsync(CancellationToken ct)
    {
        if (_token is not null && _expiraEm - tempo.GetUtcNow() > Margem)
        {
            return _token;
        }

        try
        {
            var resposta = await api.AutenticarAsync(dispositivoId, chave(), ct);
            (_token, _expiraEm) = (resposta.Token, resposta.ExpiraEm);
            return _token;
        }
        catch (DispositivoRevogadoException)
        {
            Revogado = true;
            throw;
        }
    }

    public void Invalidar() => _token = null;
}

/// <summary>Chamadas do terminal ao servidor pelos métodos do hub (com o mesmo limite de 15 s das demais).</summary>
internal sealed class CanalComandosHub(HubConnection conexao) : ICanalComandos
{
    private static readonly TimeSpan Limite = TimeSpan.FromSeconds(15);

    public async Task<bool> IniciarAsync(Guid comandoId, CancellationToken ct)
    {
        using var limite = Limitar(ct);
        return await conexao.InvokeAsync<bool>(ProtocoloAgente.MetodosHub.IniciarComando, comandoId, limite.Token);
    }

    public async Task EnviarSaidaAsync(SaidaComandoAgente saida, CancellationToken ct)
    {
        using var limite = Limitar(ct);
        await conexao.InvokeAsync(ProtocoloAgente.MetodosHub.EnviarSaidaComando, saida, limite.Token);
    }

    public async Task FinalizarAsync(FinalizacaoComandoAgente finalizacao, CancellationToken ct)
    {
        using var limite = Limitar(ct);
        await conexao.InvokeAsync(ProtocoloAgente.MetodosHub.FinalizarComando, finalizacao, limite.Token);
    }

    private static CancellationTokenSource Limitar(CancellationToken ct)
    {
        var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(Limite);
        return limite;
    }
}
/// <summary>Respostas de processos e serviços pelos métodos do hub (limite de 15 s, como as demais).</summary>
internal sealed class CanalGerenciamentoHub(HubConnection conexao) : ICanalGerenciamento
{
    private static readonly TimeSpan Limite = TimeSpan.FromSeconds(15);

    public Task ResponderProcessosAsync(ListaProcessosAgente lista, CancellationToken ct) =>
        InvocarAsync(ProtocoloAgente.MetodosHub.ResponderProcessos, lista, ct);

    public Task ResponderServicosAsync(ListaServicosAgente lista, CancellationToken ct) =>
        InvocarAsync(ProtocoloAgente.MetodosHub.ResponderServicos, lista, ct);

    public Task ResponderAcaoAsync(ResultadoAcaoAgente resultado, CancellationToken ct) =>
        InvocarAsync(ProtocoloAgente.MetodosHub.ResponderAcaoGerenciamento, resultado, ct);

    private async Task InvocarAsync(string metodo, object argumento, CancellationToken ct)
    {
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(Limite);
        await conexao.InvokeAsync(metodo, argumento, limite.Token);
    }
}

/// <summary>Respostas de arquivos pelo método do hub. 30 s: a resposta de um bloco leva até 256 KB.</summary>
internal sealed class CanalArquivosHub(HubConnection conexao) : ICanalArquivos
{
    private static readonly TimeSpan Limite = TimeSpan.FromSeconds(30);

    public async Task ResponderAsync(RespostaArquivoAgente resposta, CancellationToken ct)
    {
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(Limite);
        await conexao.InvokeAsync(ProtocoloAgente.MetodosHub.ResponderArquivo, resposta, limite.Token);
    }
}

/// <summary>Chamadas do acesso remoto ao servidor pelos métodos do hub.</summary>
internal sealed class CanalSessoesHub(HubConnection conexao) : ICanalSessoes
{
    public Task AtualizarAsync(AtualizacaoSessaoAgente atualizacao, CancellationToken ct) =>
        conexao.InvokeAsync(ProtocoloAgente.MetodosHub.AtualizarSessaoRemota, atualizacao, ct);

    public Task EnviarSinalAsync(SinalSessaoRemota sinal, CancellationToken ct) =>
        conexao.InvokeAsync(ProtocoloAgente.MetodosHub.EnviarSinalSessaoRemota, sinal, ct);
}
