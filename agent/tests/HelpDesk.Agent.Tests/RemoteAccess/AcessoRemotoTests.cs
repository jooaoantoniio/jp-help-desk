using System.Collections.Concurrent;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.RemoteAccess;
using HelpDesk.Agent.SessionHelper;
using HelpDesk.Agent.SessionHelper.Barra;
using HelpDesk.Agent.SessionHelper.Captura;
using HelpDesk.Agent.SessionHelper.Codificacao;
using HelpDesk.Agent.SessionHelper.Entrada;
using HelpDesk.Agent.SessionHelper.Ipc;
using Microsoft.Extensions.Logging.Abstractions;

namespace HelpDesk.Agent.Tests.RemoteAccess;

/// <summary>
/// Coordenador da sessão com o pipe e o laço do helper reais (no mesmo processo). Falsos: a pergunta ao usuário, a
/// captura, o codificador, a barra e a conexão WebRTC.
/// </summary>
[Collection(nameof(AcessoRemotoTests))] // altera limites estáticos
public class AcessoRemotoTests
{
    private static readonly TimeSpan Limite = TimeSpan.FromSeconds(10);
    private static readonly SessaoRemotaAgente Pedido = new(Guid.NewGuid(), "Ana Técnica", "Chamado #42 — impressora", []);

    // ---------- Falsos ----------

    private sealed class AmbienteFalso : IAmbienteSessao
    {
        public SessaoUsuario? Sessao { get; set; } = new(1, @"EMPRESA\joao");
        public RespostaAceite Resposta { get; set; } = RespostaAceite.Permitido;
        public TaskCompletionSource? Segurar { get; set; }
        public List<string> Perguntas { get; } = [];
        public List<int> SessoesPerguntadas { get; } = [];

        public int? Console { get; set; }

        /// <summary>Sessões do Windows (4c). Vazio: só a do console, como o padrão da interface.</summary>
        public List<SessaoWindowsAgente>? Lista { get; set; }

        public SessaoUsuario? SessaoAtiva() => Sessao;

        public IReadOnlyList<SessaoWindowsAgente> Sessoes() => Lista
            ?? (Sessao is { } s ? [new SessaoWindowsAgente(s.SessaoId, s.Usuario, TiposSessaoWindows.Console, EstadosSessaoWindows.Ativa)] : []);

        public int? SessaoConsole() => Sessao?.SessaoId ?? Console;

        public async Task<RespostaAceite> PerguntarAsync(int sessaoId, string titulo, string mensagem, TimeSpan limite, CancellationToken ct)
        {
            lock (Perguntas)
            {
                Perguntas.Add(mensagem);
                SessoesPerguntadas.Add(sessaoId);
            }
            if (Segurar is not null)
            {
                await Segurar.Task;
            }
            return Resposta;
        }
    }

    private sealed class CapturaFalsa : ICapturaTela
    {
        private readonly byte[] _imagem = new byte[64 * 48 * 4];
        public int Largura => 64;
        public int Altura => 48;
        public int Passo => 64 * 4;
        public ReadOnlySpan<byte> Imagem => _imagem;

        public bool Capturar(int esperaMs)
        {
            _imagem[0]++;
            return true;
        }

        public void Dispose() { }
    }

    private sealed class CodificadorFalso(ConcurrentQueue<bool> chaves) : ICodificadorVideo
    {
        public byte[]? Codificar(ReadOnlySpan<byte> nv12, long horario100ns, bool forcarChave)
        {
            chaves.Enqueue(forcarChave);
            return forcarChave ? [0, 0, 0, 1, 0x67, 1, 0, 0, 0, 1, 0x68, 1, 0, 0, 1, 0x65, 9] : [0, 0, 0, 1, 0x41, 9];
        }

        public void Dispose() { }
    }

    private sealed class BarraFalsa(Action aoEncerrar, Action? aoRetirarControle, Lancador lancador) : IBarraSessao
    {
        public bool TemSoVer => aoRetirarControle is not null;
        public void ClicarEncerrar() => aoEncerrar();
        public void ClicarSoVer() => aoRetirarControle!();
        public void Dispose() => lancador.BarraAberta = false;
    }

    /// <summary>"Abre o helper": roda o HelperSessao real neste processo, conectado ao pipe que o serviço criou.</summary>
    private sealed class Lancador : ILancadorHelper
    {
        public int Iniciados;
        public int? SessaoIniciada;
        public bool TelaSegura { get; set; }
        public bool AlcancaTelaSegura => TelaSegura;
        public HashSet<int>? Alcancaveis { get; set; }
        public bool AlcancaSessao(int sessaoId) => Alcancaveis?.Contains(sessaoId) ?? true;
        public string? ErroCodificador { get; set; }
        public volatile bool BarraAberta;
        public BarraFalsa? Barra;
        public OpcoesBarra? OpcoesBarra;
        public InjetorDeTeste? Injetor;
        public ConcurrentQueue<bool> Chaves { get; } = new();
        public Task<int>? Execucao;

        public IProcessoHelper Iniciar(int sessaoId, string pipe)
        {
            Interlocked.Increment(ref Iniciados);
            SessaoIniciada = sessaoId;
            var recursos = new RecursosHelper(
                () => [new MonitorSessao(0, @"\\.\DISPLAY1", 0, 0, 64, 48, true)],
                _ => new CapturaFalsa(),
                (_, _, _, _) => ErroCodificador is null ? new CodificadorFalso(Chaves) : throw new CodificadorIndisponivelException(ErroCodificador),
                (opcoes, aoEncerrar, aoRetirarControle) =>
                {
                    BarraAberta = true;
                    OpcoesBarra = opcoes;
                    return Barra = new BarraFalsa(aoEncerrar, aoRetirarControle, this);
                },
                _ => Injetor = new InjetorDeTeste(),
                TimeProvider.System);

            Execucao = Task.Run(async () =>
            {
                await using var canal = await PipeHelper.ConectarAsync(pipe, Limite, CancellationToken.None);
                return await new HelperSessao(canal, recursos).ExecutarAsync(CancellationToken.None);
            });
            return new Processo(Execucao);
        }

        private sealed class Processo(Task<int> execucao) : IProcessoHelper
        {
            public int Pid => Environment.ProcessId;
            public Task<int> AguardarSaidaAsync(CancellationToken ct) => execucao.WaitAsync(ct);
            public void Encerrar() { }
            public void Dispose() { }
        }
    }

    private sealed class VideoFalso : IConexaoVideo
    {
        public event Action<SinalSessaoRemota>? CandidatoLocal;
        public event Action<EstadoConexaoVideo>? EstadoAlterado;
        public event Action? QuadroChavePedido;
        public event Action<string>? EntradaRecebida;
        public event Action? EntradaEncerrada;

        public ConcurrentQueue<(uint Duracao, byte[] Quadro)> Quadros { get; } = new();
        public string? Resposta;
        public ConcurrentQueue<string> Candidatos { get; } = new();
        public bool Descartada;

        public Task<string> CriarOfertaAsync()
        {
            CandidatoLocal?.Invoke(new SinalSessaoRemota(Pedido.SessaoId, TiposSinal.Candidato, null, "candidate:1 1 udp 1 10.0.0.1 5000 typ host", "0", 0));
            return Task.FromResult("v=0 oferta");
        }

        public void AplicarResposta(string sdp)
        {
            if (sdp == "ruim")
            {
                throw new SinalInvalidoException("Resposta do navegador recusada.");
            }
            Resposta = sdp;
        }

        public void AdicionarCandidato(string candidato, string? sdpMid, int? sdpMLineIndex) => Candidatos.Enqueue(candidato);
        public void EnviarQuadro(uint duracao90kHz, byte[] annexB) => Quadros.Enqueue((duracao90kHz, annexB));
        public void Conectar() => EstadoAlterado?.Invoke(EstadoConexaoVideo.Conectada);
        public void Fechar() => EstadoAlterado?.Invoke(EstadoConexaoVideo.Encerrada);
        public void PedirChave() => QuadroChavePedido?.Invoke();
        public void Entrada(string json) => EntradaRecebida?.Invoke(json);
        public void FecharEntrada() => EntradaEncerrada?.Invoke();
        public void Dispose() => Descartada = true;
    }

    /// <summary>Trava local do acesso não assistido (bloqueada, como numa instalação padrão).</summary>
    private sealed class TravaFalsa() : TravaAcessoNaoAssistido(null!)
    {
        public volatile bool Liberada;
        public override bool Liberado() => Liberada;
    }

    private sealed class CtrlAltDelFalso : ICtrlAltDel
    {
        public int Enviados;
        public string? Recusa { get; set; }

        public string? Enviar()
        {
            if (Recusa is null)
            {
                Interlocked.Increment(ref Enviados);
            }
            return Recusa;
        }
    }

    private sealed class Cenario
    {
        public AmbienteFalso Ambiente { get; } = new();
        public TravaFalsa Trava { get; } = new();
        public Lancador Lancador { get; } = new();
        public VideoFalso Video { get; } = new();
        public CanalSessoesDeTeste Canal { get; } = new();
        public CancellationTokenSource Conexao { get; } = new();
        public CtrlAltDelFalso CtrlAltDel { get; } = new();
        public LoggerDeTeste<AcessoRemoto> Log { get; } = new();
        public AcessoRemoto Acesso { get; }

        public Cenario() => Acesso = new AcessoRemoto(Ambiente, Trava, Lancador, CtrlAltDel, _ => Video, TimeProvider.System, Log);

        public void Receber(SessaoRemotaAgente? pedido = null) => Acesso.Receber(pedido ?? Pedido, Canal, Conexao.Token);

        public Task EsperarStatusAsync(string status) => Esperar.AteAsync(() => Canal.Status.Contains(status), Limite);

        public async Task<AtualizacaoSessaoAgente> FinalAsync()
        {
            await Acesso.AguardarAsync();
            return Canal.Atualizacoes.Last();
        }
    }

    // ---------- Recusas: nada é capturado ----------

    [Fact]
    public async Task Sem_usuario_na_tela_recusa_sem_perguntar_nem_abrir_o_helper()
    {
        var c = new Cenario();
        c.Ambiente.Sessao = null;

        c.Receber();
        var final = await c.FinalAsync();

        Assert.Equal(StatusSessaoAgente.Recusada, final.Status);
        Assert.Contains("Nenhum usuário", final.Mensagem);
        Assert.Empty(c.Ambiente.Perguntas);
        Assert.Equal(0, c.Lancador.Iniciados);
    }

    [Theory]
    [InlineData(RespostaAceite.Negado, "negou")]
    [InlineData(RespostaAceite.SemResposta, "não respondeu em 60 s")]
    public async Task Usuario_que_nega_ou_nao_responde_recusa_sem_abrir_o_helper(RespostaAceite resposta, string mensagem)
    {
        var c = new Cenario();
        c.Ambiente.Resposta = resposta;

        c.Receber();
        var final = await c.FinalAsync();

        Assert.Equal([StatusSessaoAgente.AguardandoAceite, StatusSessaoAgente.Recusada], c.Canal.Status);
        Assert.Contains(mensagem, final.Mensagem);
        Assert.Equal(@"EMPRESA\joao", final.UsuarioLocal);
        Assert.Equal(0, c.Lancador.Iniciados);
        Assert.Empty(c.Canal.Sinais);
    }

    [Fact]
    public void Pedido_mostra_quem_pede_o_motivo_que_e_so_ver_a_tela_e_o_tempo_limite()
    {
        var texto = AcessoRemoto.TextoPedido(Pedido);

        Assert.Contains("Ana Técnica", texto);
        Assert.Contains("Chamado #42 — impressora", texto);
        Assert.Contains("VER a tela", texto);
        Assert.Contains("Encerrar", texto);
        Assert.Contains("60 segundos", texto);
    }

    [Fact]
    public async Task Segundo_pedido_durante_uma_sessao_e_recusado()
    {
        var c = new Cenario();
        c.Ambiente.Segurar = new TaskCompletionSource();
        c.Receber();
        await c.EsperarStatusAsync(StatusSessaoAgente.AguardandoAceite);

        var outro = Pedido with { SessaoId = Guid.NewGuid() };
        c.Receber(outro);

        await Esperar.AteAsync(() => c.Canal.Atualizacoes.Any(a => a.SessaoId == outro.SessaoId), Limite);
        var recusa = c.Canal.Atualizacoes.Single(a => a.SessaoId == outro.SessaoId);
        Assert.Equal(StatusSessaoAgente.Recusada, recusa.Status);
        Assert.Contains("Já existe", recusa.Mensagem);

        c.Ambiente.Segurar.SetResult();
        c.Acesso.Encerrar(Pedido.SessaoId);
        await c.FinalAsync();
    }

    // ---------- Não assistido (ADR-018) ----------

    [Fact]
    public async Task Nao_assistido_com_a_trava_local_bloqueada_e_recusado_sem_perguntar_nem_abrir_o_helper()
    {
        var c = new Cenario(); // trava bloqueada (padrão da instalação)

        c.Receber(Pedido with { NaoAssistido = true, Controle = true });
        var final = await c.FinalAsync();

        Assert.Equal([StatusSessaoAgente.Recusada], c.Canal.Status);
        Assert.Contains("trava local", final.Mensagem);
        Assert.Empty(c.Ambiente.Perguntas);
        Assert.Equal(0, c.Lancador.Iniciados);
        Assert.Empty(c.Canal.Sinais);
    }

    [Fact]
    public async Task Nao_assistido_liberado_nao_pergunta_mas_a_barra_aparece_e_diz_que_foi_sem_aceite()
    {
        var c = new Cenario();
        c.Trava.Liberada = true;

        c.Receber(Pedido with { NaoAssistido = true, Controle = true });
        await Esperar.AteAsync(() => c.Canal.Sinais.Any(s => s.Tipo == TiposSinal.Oferta), Limite);

        Assert.Equal([StatusSessaoAgente.Conectando], c.Canal.Status); // sem AGUARDANDO_ACEITE
        Assert.Empty(c.Ambiente.Perguntas);
        Assert.True(c.Lancador.BarraAberta);
        Assert.Equal(new OpcoesBarra("Ana Técnica", NaoAssistido: true), c.Lancador.OpcoesBarra);
        Assert.True(c.Lancador.Barra!.TemSoVer); // o usuário pode tirar o controle e encerrar, como no assistido

        c.Video.Conectar();
        await c.EsperarStatusAsync(StatusSessaoAgente.Ativa);
        c.Lancador.Barra.ClicarEncerrar();
        var final = await c.FinalAsync();
        Assert.Equal(StatusSessaoAgente.Encerrada, final.Status);
        Assert.Equal(@"EMPRESA\joao", final.UsuarioLocal);
    }

    // ---------- Tela de login (ADR-018, 4b) ----------

    [Fact]
    public async Task Nao_assistido_como_SYSTEM_sem_ninguem_conectado_abre_a_tela_de_login_com_a_barra()
    {
        var c = new Cenario();
        c.Trava.Liberada = true;
        c.Ambiente.Sessao = null;
        c.Ambiente.Console = 1;
        c.Lancador.TelaSegura = true;

        c.Receber(Pedido with { NaoAssistido = true, Controle = true });
        await Esperar.AteAsync(() => c.Canal.Sinais.Any(s => s.Tipo == TiposSinal.Oferta), Limite);

        Assert.Equal(1, c.Lancador.SessaoIniciada);
        Assert.Empty(c.Ambiente.Perguntas);
        Assert.True(c.Lancador.BarraAberta); // quem chegar à tela de login vê o aviso
        Assert.Equal(AcessoRemoto.TelaDeLogin, c.Canal.Atualizacoes.Last().UsuarioLocal);

        c.Acesso.Encerrar(Pedido.SessaoId);
        Assert.Equal(AcessoRemoto.TelaDeLogin, (await c.FinalAsync()).UsuarioLocal);
    }

    [Theory]
    [InlineData(false, true)]  // assistido: não há a quem perguntar
    [InlineData(true, false)]  // não assistido fora do serviço: o helper não veria a tela de login
    public async Task Sem_ninguem_conectado_so_o_nao_assistido_como_SYSTEM_abre_a_tela_de_login(bool naoAssistido, bool telaSegura)
    {
        var c = new Cenario();
        c.Trava.Liberada = true;
        c.Ambiente.Sessao = null;
        c.Ambiente.Console = 1;
        c.Lancador.TelaSegura = telaSegura;

        c.Receber(Pedido with { NaoAssistido = naoAssistido });
        var final = await c.FinalAsync();

        Assert.Equal(StatusSessaoAgente.Recusada, final.Status);
        Assert.Contains("Nenhum usuário", final.Mensagem);
        Assert.Equal(naoAssistido, final.Mensagem!.Contains("instalado como serviço"));
        Assert.Empty(c.Ambiente.Perguntas);
        Assert.Equal(0, c.Lancador.Iniciados);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pedido_assistido_pergunta_mesmo_com_a_trava_liberada(bool controle)
    {
        var c = new Cenario();
        c.Trava.Liberada = true;
        c.Ambiente.Resposta = RespostaAceite.Negado;

        c.Receber(Pedido with { Controle = controle });
        var final = await c.FinalAsync();

        Assert.Single(c.Ambiente.Perguntas);
        Assert.Equal([StatusSessaoAgente.AguardandoAceite, StatusSessaoAgente.Recusada], c.Canal.Status);
        Assert.Equal(0, c.Lancador.Iniciados); // negado: nada foi aberto
    }

    // ---------- Sessão aceita ----------

    [Fact]
    public async Task Sessao_aceita_mostra_a_barra_oferece_video_repassa_quadros_e_termina_quando_o_tecnico_encerra()
    {
        var c = new Cenario();
        c.Receber();

        // Oferta e candidato do agente vão ao servidor.
        await Esperar.AteAsync(() => c.Canal.Sinais.Any(s => s.Tipo == TiposSinal.Oferta), Limite);
        Assert.Equal([StatusSessaoAgente.AguardandoAceite, StatusSessaoAgente.Conectando], c.Canal.Status);
        Assert.Contains(c.Canal.Sinais, s => s.Tipo == TiposSinal.Candidato && s.Candidato!.StartsWith("candidate:"));
        Assert.True(c.Lancador.BarraAberta);

        // Resposta e candidato do navegador chegam à conexão.
        c.Acesso.ReceberSinal(new SinalSessaoRemota(Pedido.SessaoId, TiposSinal.Resposta, "v=0 resposta", null, null, null));
        c.Acesso.ReceberSinal(new SinalSessaoRemota(Pedido.SessaoId, TiposSinal.Candidato, null, "candidate:2 1 udp 1 10.0.0.2 6000 typ host", "0", 0));
        c.Acesso.ReceberSinal(new SinalSessaoRemota(Guid.NewGuid(), TiposSinal.Candidato, null, "candidate:de-outra-sessao", "0", 0));
        Assert.Equal("v=0 resposta", c.Video.Resposta);
        Assert.Equal(["candidate:2 1 udp 1 10.0.0.2 6000 typ host"], c.Video.Candidatos);

        c.Video.Conectar();
        await c.EsperarStatusAsync(StatusSessaoAgente.Ativa);
        await Esperar.AteAsync(() => c.Video.Quadros.Count >= 3, Limite);
        Assert.Equal(3000u, c.Video.Quadros.First().Duracao); // primeiro quadro

        // PLI do navegador → o helper gera um quadro-chave.
        var chavesAntes = c.Lancador.Chaves.Count(k => k);
        c.Video.PedirChave();
        await Esperar.AteAsync(() => c.Lancador.Chaves.Count(k => k) > chavesAntes, Limite);

        c.Acesso.Encerrar(Pedido.SessaoId);
        var final = await c.FinalAsync();

        Assert.Equal(StatusSessaoAgente.Encerrada, final.Status);
        Assert.Equal("Encerrada pelo técnico.", final.Mensagem);
        Assert.Equal(0, await c.Lancador.Execucao!.WaitAsync(Limite)); // helper saiu
        Assert.False(c.Lancador.BarraAberta);
        Assert.True(c.Video.Descartada);
    }

    [Fact]
    public async Task Usuario_que_clica_encerrar_na_barra_termina_a_sessao()
    {
        var c = new Cenario();
        c.Receber();
        await Esperar.AteAsync(() => c.Canal.Sinais.Any(s => s.Tipo == TiposSinal.Oferta), Limite);
        c.Video.Conectar();
        await c.EsperarStatusAsync(StatusSessaoAgente.Ativa);

        c.Lancador.Barra!.ClicarEncerrar();
        var final = await c.FinalAsync();

        Assert.Equal(StatusSessaoAgente.Encerrada, final.Status);
        Assert.Contains(@"Encerrada por EMPRESA\joao na barra", final.Mensagem);
        Assert.False(c.Lancador.BarraAberta);
    }

    [Fact]
    public async Task Navegador_que_fecha_a_conexao_termina_a_sessao()
    {
        var c = new Cenario();
        c.Receber();
        await Esperar.AteAsync(() => c.Canal.Sinais.Any(s => s.Tipo == TiposSinal.Oferta), Limite);
        c.Video.Conectar();
        await c.EsperarStatusAsync(StatusSessaoAgente.Ativa);

        c.Video.Fechar();
        var final = await c.FinalAsync();

        Assert.Equal(StatusSessaoAgente.Encerrada, final.Status);
        Assert.Contains("navegador", final.Mensagem);
    }

    [Fact]
    public async Task Queda_do_canal_com_o_servidor_encerra_a_sessao_e_o_helper()
    {
        var c = new Cenario();
        c.Receber();
        await Esperar.AteAsync(() => c.Canal.Sinais.Any(s => s.Tipo == TiposSinal.Oferta), Limite);
        c.Video.Conectar();
        await c.EsperarStatusAsync(StatusSessaoAgente.Ativa);

        await c.Conexao.CancelAsync();
        await c.Acesso.AguardarAsync();

        Assert.Equal(0, await c.Lancador.Execucao!.WaitAsync(Limite));
        Assert.False(c.Lancador.BarraAberta);
        Assert.Equal("A conexão com o servidor caiu.", c.Canal.Atualizacoes.Last().Mensagem);
    }

    [Fact]
    public async Task Video_que_nao_conecta_no_limite_falha_e_fecha_o_helper()
    {
        var anterior = AcessoRemoto.LimiteConexao;
        AcessoRemoto.LimiteConexao = TimeSpan.FromMilliseconds(500);
        try
        {
            var c = new Cenario();
            c.Receber();
            var final = await c.FinalAsync();

            Assert.Equal(StatusSessaoAgente.Falhou, final.Status);
            Assert.Contains("não foi estabelecida", final.Mensagem);
            Assert.DoesNotContain(StatusSessaoAgente.Ativa, c.Canal.Status);
            Assert.False(c.Lancador.BarraAberta);
        }
        finally
        {
            AcessoRemoto.LimiteConexao = anterior;
        }
    }

    [Fact]
    public async Task Resposta_SDP_invalida_encerra_a_sessao()
    {
        var c = new Cenario();
        c.Receber();
        await Esperar.AteAsync(() => c.Canal.Sinais.Any(s => s.Tipo == TiposSinal.Oferta), Limite);

        c.Acesso.ReceberSinal(new SinalSessaoRemota(Pedido.SessaoId, TiposSinal.Resposta, "ruim", null, null, null));
        var final = await c.FinalAsync();

        Assert.Equal(StatusSessaoAgente.Encerrada, final.Status);
        Assert.False(c.Lancador.BarraAberta);
    }

    // ---------- Controle (mouse e teclado, parte 3) ----------

    private static readonly SessaoRemotaAgente PedidoControle = Pedido with { SessaoId = Guid.NewGuid(), Controle = true };

    private static async Task<Cenario> AtivaAsync(SessaoRemotaAgente pedido, Action<Cenario>? preparar = null)
    {
        var c = new Cenario();
        preparar?.Invoke(c);
        c.Receber(pedido);
        await Esperar.AteAsync(() => c.Canal.Sinais.Any(s => s.Tipo == TiposSinal.Oferta), Limite);
        c.Video.Conectar();
        await c.EsperarStatusAsync(StatusSessaoAgente.Ativa);
        return c;
    }

    [Fact]
    public void Pedido_com_controle_diz_ver_e_controlar_e_explica_o_so_ver()
    {
        var texto = AcessoRemoto.TextoPedido(PedidoControle);

        Assert.Contains("VER E CONTROLAR (mouse e teclado)", texto);
        Assert.Contains("\"Só ver\"", texto);
        Assert.DoesNotContain("VER E CONTROLAR", AcessoRemoto.TextoPedido(Pedido));
    }

    [Fact]
    public async Task Com_controle_mouse_e_teclado_validos_chegam_ao_helper_em_ordem_e_o_resto_e_descartado()
    {
        var c = await AtivaAsync(PedidoControle);
        Assert.True(c.Lancador.Barra!.TemSoVer);

        c.Video.Entrada("""{"t":"k","c":"ShiftLeft","d":true}""");
        c.Video.Entrada("""{"t":"m","x":0.5,"y":1}""");
        c.Video.Entrada("""{"t":"x"}""");                               // tipo desconhecido
        c.Video.Entrada("""{"t":"m","x":1.5,"y":0}""");                 // fora da imagem
        c.Video.Entrada("""{"t":"k","c":"CtrlAltDel","d":true}""");      // tecla que não existe
        c.Video.Entrada("""{"t":"b","b":0,"d":true,"x":0,"y":0}""");
        c.Video.Entrada("""{"t":"b","b":0,"d":false,"x":0,"y":0}""");
        c.Video.Entrada("""{"t":"k","c":"ShiftLeft","d":false}""");

        await Esperar.AteAsync(() => c.Lancador.Injetor!.Aplicados.Count == 5, Limite);
        Assert.Equal(
        [
            EventoEntrada.Tecla(0x2A, true),
            EventoEntrada.Mover(32768, 65535),
            EventoEntrada.Botao(BotaoMouse.Esquerdo, true, 0, 0),
            EventoEntrada.Botao(BotaoMouse.Esquerdo, false, 0, 0),
            EventoEntrada.Tecla(0x2A, false),
        ], c.Lancador.Injetor!.Aplicados);

        c.Acesso.Encerrar(PedidoControle.SessaoId);
        await c.FinalAsync();
        Assert.True(c.Lancador.Injetor.Solturas >= 1); // fim da sessão solta tudo
    }

    // ---------- Ctrl+Alt+Del (ADR-018, 4b) ----------

    [Fact]
    public async Task Ctrl_Alt_Del_com_a_trava_liberada_vai_pelo_servico_uma_vez_e_nunca_ao_helper()
    {
        var c = await AtivaAsync(PedidoControle);
        c.Trava.Liberada = true;

        c.Video.Entrada("""{"t":"k","c":"KeyA","d":true}""");
        c.Video.Entrada("""{"t":"cad"}""");
        c.Video.Entrada("""{"t":"cad"}"""); // clique repetido: ignorado (intervalo mínimo)
        c.Video.Entrada("""{"t":"k","c":"KeyA","d":false}""");

        await Esperar.AteAsync(() => c.Lancador.Injetor!.Aplicados.Count == 2, Limite);
        Assert.Equal(1, c.CtrlAltDel.Enviados);
        Assert.DoesNotContain(c.Lancador.Injetor!.Aplicados, e => e.Tipo == TipoEntrada.CtrlAltDel);
        Assert.Contains(c.Log.Mensagens, m => m.Texto.Contains("enviou Ctrl+Alt+Del"));

        c.Acesso.Encerrar(PedidoControle.SessaoId);
        await c.FinalAsync();
    }

    [Fact]
    public async Task Ctrl_Alt_Del_com_a_trava_bloqueada_nao_e_enviado()
    {
        var c = await AtivaAsync(PedidoControle); // assistido, trava bloqueada
        c.Video.Entrada("""{"t":"cad"}""");
        c.Video.Entrada("""{"t":"k","c":"KeyA","d":true}""");

        await Esperar.AteAsync(() => c.Lancador.Injetor!.Aplicados.Count == 1, Limite);
        Assert.Equal(0, c.CtrlAltDel.Enviados);
        Assert.Contains(c.Log.Mensagens, m => m.Texto.Contains("Ctrl+Alt+Del") && m.Texto.Contains("trava"));

        c.Acesso.Encerrar(PedidoControle.SessaoId);
        await c.FinalAsync();
    }

    [Fact]
    public async Task Ctrl_Alt_Del_depois_do_so_ver_nao_e_enviado()
    {
        var c = await AtivaAsync(PedidoControle);
        c.Trava.Liberada = true;
        c.Lancador.Barra!.ClicarSoVer();
        await Esperar.AteAsync(() => c.Canal.Atualizacoes.Any(a => a.ControleRetirado), Limite);

        c.Video.Entrada("""{"t":"cad"}""");
        await Task.Delay(300);

        Assert.Equal(0, c.CtrlAltDel.Enviados);
        c.Acesso.Encerrar(PedidoControle.SessaoId);
        await c.FinalAsync();
    }

    [Fact]
    public void Ctrl_Alt_Del_e_um_evento_proprio_que_o_helper_recusa()
    {
        Assert.Equal(EventoEntrada.CtrlAltDel(), ProtocoloEntrada.Ler("""{"t":"cad"}"""));
        Assert.Throws<InvalidDataException>(() => EventoEntrada.Ler(EventoEntrada.CtrlAltDel().Serializar()));
    }

    [Fact]
    public async Task Sem_pedido_de_controle_nenhuma_entrada_e_aplicada()
    {
        var c = await AtivaAsync(Pedido);
        Assert.False(c.Lancador.Barra!.TemSoVer);

        c.Video.Entrada("""{"t":"k","c":"KeyA","d":true}""");
        c.Video.Entrada("""{"t":"m","x":0.5,"y":0.5}""");
        await Task.Delay(300);

        Assert.Null(c.Lancador.Injetor); // nem foi criado
        c.Acesso.Encerrar(Pedido.SessaoId);
        await c.FinalAsync();
    }

    [Fact]
    public async Task So_ver_na_barra_desliga_o_controle_avisa_o_servidor_e_a_sessao_continua()
    {
        var c = await AtivaAsync(PedidoControle);
        c.Video.Entrada("""{"t":"k","c":"KeyA","d":true}""");
        await Esperar.AteAsync(() => c.Lancador.Injetor!.Aplicados.Count == 1, Limite);

        c.Lancador.Barra!.ClicarSoVer();

        await Esperar.AteAsync(() => c.Canal.Atualizacoes.Any(a => a.ControleRetirado), Limite);
        var aviso = c.Canal.Atualizacoes.Single(a => a.ControleRetirado);
        Assert.Equal(StatusSessaoAgente.Ativa, aviso.Status);
        Assert.Contains(@"EMPRESA\joao tirou o controle", aviso.Mensagem);
        Assert.True(c.Lancador.Injetor!.Solturas >= 1); // o "A" pressionado foi solto

        c.Video.Entrada("""{"t":"k","c":"KeyB","d":true}""");
        await Task.Delay(300);
        Assert.Single(c.Lancador.Injetor.Aplicados); // nada depois do "Só ver"
        Assert.False(c.Canal.Atualizacoes.Last().Status is StatusSessaoAgente.Encerrada); // continua vendo

        c.Acesso.Encerrar(PedidoControle.SessaoId);
        Assert.Equal(StatusSessaoAgente.Encerrada, (await c.FinalAsync()).Status);
    }

    [Fact]
    public async Task Canal_de_entrada_fechado_solta_o_que_estava_pressionado()
    {
        var c = await AtivaAsync(PedidoControle);
        c.Video.Entrada("""{"t":"k","c":"ControlLeft","d":true}""");
        await Esperar.AteAsync(() => c.Lancador.Injetor!.Aplicados.Count == 1, Limite);

        c.Video.FecharEntrada();

        await Esperar.AteAsync(() => c.Lancador.Injetor!.Aplicados.Any(e => e.Tipo == TipoEntrada.SoltarTudo), Limite);
        c.Acesso.Encerrar(PedidoControle.SessaoId);
        await c.FinalAsync();
    }

    [Fact]
    public async Task Rajada_de_movimentos_e_limitada_mas_soltar_tecla_sempre_passa()
    {
        var c = await AtivaAsync(PedidoControle);
        c.Video.Entrada("""{"t":"k","c":"KeyA","d":true}""");
        for (var i = 0; i < 2000; i++)
        {
            c.Video.Entrada("""{"t":"m","x":0.1,"y":0.1}""");
        }
        c.Video.Entrada("""{"t":"k","c":"KeyA","d":false}""");

        await Esperar.AteAsync(() => c.Lancador.Injetor!.Aplicados.Any(e => e is { Tipo: TipoEntrada.Tecla, Pressionado: false }), Limite);
        Assert.True(c.Lancador.Injetor!.Aplicados.Count(e => e.Tipo == TipoEntrada.Mover) <= LimiteEventos.PadraoPorSegundo + 10);

        c.Acesso.Encerrar(PedidoControle.SessaoId);
        await c.FinalAsync();
    }

    [Theory]
    [InlineData(null, 0L, 3000u)]
    [InlineData(0L, 666_666L, 5999u)] // 1/15 s
    [InlineData(10L, 5L, 3000u)]      // horário voltou: trata como primeiro
    public void Horario_do_helper_vira_relogio_RTP_de_90kHz(long? anterior, long atual, uint esperado)
    {
        Assert.Equal(esperado, AcessoRemoto.Duracao90kHz(anterior, atual));
    }
    // ---------- Escolha da sessão do Windows (4c) ----------

    private static readonly List<SessaoWindowsAgente> TresSessoes =
    [
        new(1, @"EMPRESA\joao", TiposSessaoWindows.Console, EstadosSessaoWindows.Ativa),
        new(3, @"EMPRESA\maria", TiposSessaoWindows.Rdp, EstadosSessaoWindows.Ativa),
        new(4, @"EMPRESA\pedro", TiposSessaoWindows.Rdp, EstadosSessaoWindows.Desconectada)
    ];

    [Fact]
    public async Task Sessao_RDP_escolhida_recebe_a_pergunta_o_helper_e_fica_como_usuario_local()
    {
        var c = new Cenario();
        c.Ambiente.Lista = TresSessoes;

        c.Receber(Pedido with { SessaoWindows = 3 });
        await Esperar.AteAsync(() => c.Canal.Sinais.Any(s => s.Tipo == TiposSinal.Oferta), Limite);

        Assert.Equal([3], c.Ambiente.SessoesPerguntadas);
        Assert.Equal(3, c.Lancador.SessaoIniciada);
        Assert.Equal(@"EMPRESA\maria", c.Canal.Atualizacoes.Last().UsuarioLocal);

        c.Acesso.Encerrar(Pedido.SessaoId);
        await c.FinalAsync();
    }

    [Theory]
    [InlineData(9, "sessão 9 do Windows não existe mais")]
    [InlineData(4, @"EMPRESA\pedro está desconectada")]
    public async Task Sessao_escolhida_que_sumiu_ou_desconectou_e_recusada_sem_perguntar(int sessao, string mensagem)
    {
        var c = new Cenario();
        c.Ambiente.Lista = TresSessoes;

        c.Receber(Pedido with { SessaoWindows = sessao });
        var final = await c.FinalAsync();

        Assert.Equal([StatusSessaoAgente.Recusada], c.Canal.Status);
        Assert.Contains(mensagem, final.Mensagem);
        Assert.Empty(c.Ambiente.Perguntas);
        Assert.Equal(0, c.Lancador.Iniciados);
    }

    [Fact]
    public async Task Outra_sessao_sem_o_agente_como_servico_e_recusada()
    {
        var c = new Cenario();
        c.Ambiente.Lista = TresSessoes;
        c.Lancador.Alcancaveis = [1]; // modo console: só a própria sessão

        c.Receber(Pedido with { SessaoWindows = 3 });
        var final = await c.FinalAsync();

        Assert.Contains("instalado como serviço", final.Mensagem);
        Assert.Empty(c.Ambiente.Perguntas);
        Assert.Equal(0, c.Lancador.Iniciados);
    }

    [Fact]
    public async Task Sessao_escolhida_sem_usuario_so_vale_no_nao_assistido_como_SYSTEM()
    {
        var semUsuario = new List<SessaoWindowsAgente> { new(1, null, TiposSessaoWindows.Console, EstadosSessaoWindows.Ativa) };

        var assistido = new Cenario();
        assistido.Ambiente.Lista = semUsuario;
        assistido.Lancador.TelaSegura = true;
        assistido.Receber(Pedido with { SessaoWindows = 1 });
        Assert.Contains("tela de login", (await assistido.FinalAsync()).Mensagem);
        Assert.Equal(0, assistido.Lancador.Iniciados);

        var naoAssistido = new Cenario();
        naoAssistido.Ambiente.Lista = semUsuario;
        naoAssistido.Lancador.TelaSegura = true;
        naoAssistido.Trava.Liberada = true;
        var pedido = Pedido with { SessaoWindows = 1, NaoAssistido = true };
        naoAssistido.Receber(pedido);
        await Esperar.AteAsync(() => naoAssistido.Canal.Sinais.Any(s => s.Tipo == TiposSinal.Oferta), Limite);
        Assert.Equal(1, naoAssistido.Lancador.SessaoIniciada);
        Assert.Equal(AcessoRemoto.TelaDeLogin, naoAssistido.Canal.Atualizacoes.Last().UsuarioLocal);
        naoAssistido.Acesso.Encerrar(pedido.SessaoId);
        await naoAssistido.FinalAsync();
    }

    [Fact]
    public void Sem_escolha_vale_a_tela_fisica_depois_a_unica_sessao_com_usuario()
    {
        var c = new Cenario();
        c.Ambiente.Lista = TresSessoes;
        Assert.Equal((new SessaoUsuario(1, @"EMPRESA\joao"), null), c.Acesso.EscolherSessao(Pedido));

        // Servidor só com RDP: ninguém na tela física e uma sessão ativa com usuário.
        c.Ambiente.Sessao = null;
        c.Ambiente.Lista = [new(1, null, TiposSessaoWindows.Console, EstadosSessaoWindows.Ativa), TresSessoes[1], TresSessoes[2]];
        Assert.Equal((new SessaoUsuario(3, @"EMPRESA\maria"), null), c.Acesso.EscolherSessao(Pedido));

        // Fora do alcance (modo console), não serve.
        c.Lancador.Alcancaveis = [1];
        Assert.Equal((null, null), c.Acesso.EscolherSessao(Pedido));
    }

    [Fact]
    public async Task Sem_escolha_e_com_duas_sessoes_com_usuario_pede_para_escolher()
    {
        var c = new Cenario();
        c.Ambiente.Sessao = null;
        c.Ambiente.Lista = [TresSessoes[1], new(5, @"EMPRESA\ana", TiposSessaoWindows.Rdp, EstadosSessaoWindows.Ativa)];

        c.Receber();
        var final = await c.FinalAsync();

        Assert.Equal(StatusSessaoAgente.Recusada, final.Status);
        Assert.Contains("escolha qual acessar", final.Mensagem);
        Assert.Equal(0, c.Lancador.Iniciados);
    }

    [Fact]
    public async Task Ctrl_Alt_Del_numa_sessao_RDP_e_ignorado_e_fica_no_log()
    {
        var pedido = PedidoControle with { SessaoWindows = 3 };
        var c = await AtivaAsync(pedido, c => c.Ambiente.Lista = TresSessoes);
        c.Trava.Liberada = true;

        c.Video.Entrada("""{"t":"cad"}""");
        c.Video.Entrada("""{"t":"k","c":"KeyA","d":true}""");

        await Esperar.AteAsync(() => c.Lancador.Injetor!.Aplicados.Count == 1, Limite);
        Assert.Equal(0, c.CtrlAltDel.Enviados);
        Assert.Contains(c.Log.Mensagens, m => m.Texto.Contains("Ctrl+Alt+Del") && m.Texto.Contains("Área de Trabalho Remota"));

        c.Acesso.Encerrar(pedido.SessaoId);
        await c.FinalAsync();
    }

    [Fact]
    public async Task Erro_do_helper_vira_a_mensagem_da_falha()
    {
        var c = new Cenario();
        c.Lancador.ErroCodificador = CodificadorH264.MensagemSemMediaFoundation(windowsServer: true);

        c.Receber();
        var final = await c.FinalAsync();

        Assert.Equal(StatusSessaoAgente.Falhou, final.Status);
        Assert.Contains("Install-WindowsFeature Server-Media-Foundation", final.Mensagem);
    }

    [Fact]
    public void Sem_Media_Foundation_a_mensagem_diz_como_instalar_no_servidor_e_no_cliente()
    {
        Assert.Contains("Install-WindowsFeature Server-Media-Foundation", CodificadorH264.MensagemSemMediaFoundation(windowsServer: true));
        var cliente = CodificadorH264.MensagemSemMediaFoundation(windowsServer: false);
        Assert.Contains("Media Feature Pack", cliente);
        Assert.DoesNotContain("Install-WindowsFeature", cliente);
    }

}

[CollectionDefinition(nameof(AcessoRemotoTests), DisableParallelization = true)]
public class AcessoRemotoTestsColecao;
