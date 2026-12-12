using System.Collections.Concurrent;
using System.Text;
using HelpDesk.Agent.Service.Instalacao;
using HelpDesk.Agent.SessionHelper;
using HelpDesk.Agent.SessionHelper.Barra;
using HelpDesk.Agent.SessionHelper.Captura;
using HelpDesk.Agent.SessionHelper.Codificacao;
using HelpDesk.Agent.SessionHelper.Ipc;

namespace HelpDesk.Agent.Tests.SessionHelper;

/// <summary>Laço do helper com captura e codificador falsos, falando pelo pipe de verdade.</summary>
public class HelperSessaoTests
{
    private static readonly TimeSpan Limite = TimeSpan.FromSeconds(10);
    private static readonly ParametrosTransmissao Parametros = new(0, 1920, 30, 1000, "Ana Técnica");

    /// <summary>Barra falsa: registra quando abriu/fechou e permite simular o clique em "Encerrar".</summary>
    private sealed class BarraFalsa(string nome, Action aoEncerrar, Action? aoRetirarControle, ConcurrentQueue<string> eventos) : IBarraSessao
    {
        public string Nome { get; } = nome;
        public bool TemSoVer => aoRetirarControle is not null;
        public void ClicarEncerrar() => aoEncerrar();
        public void ClicarSoVer() => aoRetirarControle!();
        public void Dispose() => eventos.Enqueue("barra-fechada");
    }

    private sealed class CapturaFalsa : ICapturaTela
    {
        private readonly byte[] _imagem = new byte[64 * 48 * 4];
        public volatile bool TelaMudando = true;
        public int Chamadas;
        public int Largura => 64;
        public int Altura => 48;
        public int Passo => 64 * 4;
        public ReadOnlySpan<byte> Imagem => _imagem;
        public bool Disposed;
        public PonteiroTela? Ponteiro { get; set; }
        public int VersaoPonteiro { get; set; }

        public bool Capturar(int esperaMs)
        {
            var primeira = Interlocked.Increment(ref Chamadas) == 1;
            if (!TelaMudando && !primeira)
            {
                Thread.Sleep(Math.Min(esperaMs, 20));
                return false;
            }
            _imagem[0]++;
            return true;
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class CodificadorFalso : ICodificadorVideo
    {
        public readonly List<(int Largura, int Altura)> Criados = [];
        public int Codificados;

        public byte[]? Codificar(ReadOnlySpan<byte> nv12, long horario100ns, bool forcarChave)
        {
            Codificados++;
            return forcarChave ? [0, 0, 0, 1, 0x67, 1, 0, 0, 0, 1, 0x68, 1, 0, 0, 1, 0x65, 9] : [0, 0, 0, 1, 0x41, 9];
        }

        public void Dispose() { }
    }

    private sealed class Ambiente : IAsyncDisposable
    {
        public required CanalMensagens Servico { get; init; }
        public required CanalMensagens CanalHelper { get; init; }
        public required Task<int> Execucao { get; init; }
        public required CapturaFalsa Captura { get; init; }
        public required CodificadorFalso Codificador { get; init; }
        public required ConcurrentQueue<string> Eventos { get; init; }
        public BarraFalsa? Barra { get; set; }
        public InjetorDeTeste? Injetor { get; set; }

        public async Task<Mensagem> ReceberAsync(TipoMensagem? tipo = null)
        {
            using var tempo = new CancellationTokenSource(Limite);
            while (true)
            {
                var m = await Servico.ReceberAsync(tempo.Token) ?? throw new EndOfStreamException("Helper fechou o pipe.");
                if (tipo is null || m.Tipo == tipo)
                {
                    return m;
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            await Servico.DisposeAsync();
            await Execucao.WaitAsync(Limite);
            await CanalHelper.DisposeAsync();
        }
    }

    private static async Task<Ambiente> IniciarAsync(
        Func<int, int, int, int, ICodificadorVideo>? criarCodificador = null,
        Func<int, ICapturaTela>? abrirCaptura = null,
        bool barraFalha = false)
    {
        var nome = PipeHelper.NovoNome();
        var servidor = PipeHelper.CriarServidor(nome);
        var aceitar = PipeHelper.AguardarHelperAsync(servidor, Environment.ProcessId, Limite, CancellationToken.None);
        var canalHelper = await PipeHelper.ConectarAsync(nome, Limite, CancellationToken.None);
        var servico = await aceitar;

        var eventos = new ConcurrentQueue<string>();
        var captura = new CapturaFalsa();
        var codificador = new CodificadorFalso();
        Ambiente? ambiente = null;
        var recursos = new RecursosHelper(
            () => [new MonitorSessao(0, @"\\.\DISPLAY1", 0, 0, 64, 48, true)],
            abrirCaptura ?? (_ => captura),
            criarCodificador ?? ((l, a, _, _) =>
            {
                codificador.Criados.Add((l, a));
                return new CodificadorQueRegistra(codificador, eventos);
            }),
            (opcoes, aoEncerrar, aoRetirarControle) =>
            {
                if (barraFalha)
                {
                    throw new BarraIndisponivelException("Sem área de trabalho.");
                }
                eventos.Enqueue("barra-aberta");
                var barra = new BarraFalsa(opcoes.NomeTecnico, aoEncerrar, aoRetirarControle, eventos);
                ambiente!.Barra = barra;
                return barra;
            },
            _ => ambiente!.Injetor = new InjetorDeTeste(),
            TimeProvider.System);

        var execucao = Task.Run(() => new HelperSessao(canalHelper, recursos).ExecutarAsync(CancellationToken.None));
        ambiente = new Ambiente
        {
            Servico = servico, CanalHelper = canalHelper, Execucao = execucao, Captura = captura, Codificador = codificador, Eventos = eventos
        };
        return ambiente;
    }

    /// <summary>Registra cada quadro codificado na mesma fila dos eventos da barra (para conferir a ordem).</summary>
    private sealed class CodificadorQueRegistra(CodificadorFalso interno, ConcurrentQueue<string> eventos) : ICodificadorVideo
    {
        public byte[]? Codificar(ReadOnlySpan<byte> nv12, long horario100ns, bool forcarChave)
        {
            eventos.Enqueue("quadro");
            return interno.Codificar(nv12, horario100ns, forcarChave);
        }

        public void Dispose() { }
    }

    [Fact]
    public async Task Barra_com_o_nome_do_tecnico_abre_antes_do_primeiro_quadro_e_fecha_depois_do_ultimo()
    {
        await using var a = await IniciarAsync();
        await a.ReceberAsync(TipoMensagem.Ola);
        await a.Servico.EnviarAsync(TipoMensagem.Iniciar, JsonHelper.Serializar(Parametros));
        await a.ReceberAsync(TipoMensagem.QuadroVideo);
        await a.ReceberAsync(TipoMensagem.QuadroVideo);

        await a.Servico.EnviarAsync(TipoMensagem.Parar, ReadOnlyMemory<byte>.Empty);
        Assert.Equal(0, await a.Execucao.WaitAsync(Limite));

        var eventos = a.Eventos.ToArray();
        Assert.Equal("Ana Técnica", a.Barra!.Nome);
        Assert.Equal("barra-aberta", eventos[0]);
        Assert.Equal("barra-fechada", eventos[^1]);
        Assert.Contains("quadro", eventos);
    }

    [Fact]
    public async Task Encerrar_na_barra_para_a_transmissao_e_avisa_o_servico()
    {
        await using var a = await IniciarAsync();
        await a.ReceberAsync(TipoMensagem.Ola);
        await a.Servico.EnviarAsync(TipoMensagem.Iniciar, JsonHelper.Serializar(Parametros));
        await a.ReceberAsync(TipoMensagem.QuadroVideo);

        a.Barra!.ClicarEncerrar();

        await a.ReceberAsync(TipoMensagem.EncerradoPeloUsuario);
        Assert.Equal(0, await a.Execucao.WaitAsync(Limite));
        Assert.Equal("barra-fechada", a.Eventos.ToArray()[^1]);
        Assert.True(a.Captura.Disposed);
    }

    [Fact]
    public async Task Sem_barra_nada_e_transmitido_e_o_helper_termina_com_codigo_4()
    {
        await using var a = await IniciarAsync(barraFalha: true);
        await a.ReceberAsync(TipoMensagem.Ola);
        await a.Servico.EnviarAsync(TipoMensagem.Iniciar, JsonHelper.Serializar(Parametros));

        Assert.Contains("Sem área de trabalho", Encoding.UTF8.GetString((await a.ReceberAsync(TipoMensagem.Erro)).Conteudo));
        Assert.Equal(4, await a.Execucao.WaitAsync(Limite));
        Assert.Equal(0, a.Captura.Chamadas);
        Assert.Equal(0, a.Codificador.Codificados);
    }

    [Fact]
    public async Task Apresenta_se_transmite_comecando_por_quadro_chave_e_para_quando_pedido()
    {
        await using var a = await IniciarAsync();

        var ola = JsonHelper.Ler<OlaHelper>((await a.ReceberAsync(TipoMensagem.Ola)).Conteudo);
        Assert.Equal(Environment.ProcessId, ola.ProcessoId);
        Assert.Single(ola.Monitores);

        await a.Servico.EnviarAsync(TipoMensagem.Iniciar, JsonHelper.Serializar(Parametros));
        var primeiro = QuadroVideo.Ler((await a.ReceberAsync(TipoMensagem.QuadroVideo)).Conteudo);
        var segundo = QuadroVideo.Ler((await a.ReceberAsync(TipoMensagem.QuadroVideo)).Conteudo);

        Assert.True(primeiro.Chave);
        Assert.False(segundo.Chave);
        Assert.True(segundo.Horario100ns > primeiro.Horario100ns);
        Assert.Equal([(64, 48)], a.Codificador.Criados);

        await a.Servico.EnviarAsync(TipoMensagem.Parar, ReadOnlyMemory<byte>.Empty);
        Assert.Equal(0, await a.Execucao.WaitAsync(Limite));
        Assert.True(a.Captura.Disposed);
    }

    [Fact]
    public async Task Pedido_de_quadro_chave_e_atendido_mesmo_com_a_tela_parada()
    {
        await using var a = await IniciarAsync();
        await a.ReceberAsync(TipoMensagem.Ola);
        await a.Servico.EnviarAsync(TipoMensagem.Iniciar, JsonHelper.Serializar(Parametros));
        await a.ReceberAsync(TipoMensagem.QuadroVideo);

        a.Captura.TelaMudando = false;
        await Task.Delay(200);
        var antes = a.Codificador.Codificados;
        await Task.Delay(300);
        Assert.Equal(antes, a.Codificador.Codificados); // tela parada: nada novo é codificado

        // Descarta o que estava em trânsito e pede um quadro-chave.
        await a.Servico.EnviarAsync(TipoMensagem.PedirQuadroChave, ReadOnlyMemory<byte>.Empty);
        QuadroVideo quadro;
        do
        {
            quadro = QuadroVideo.Ler((await a.ReceberAsync(TipoMensagem.QuadroVideo)).Conteudo);
        } while (!quadro.Chave);

        Assert.True(quadro.Chave);
    }

    [Fact]
    public async Task Parametros_invalidos_sao_recusados_com_erro()
    {
        await using var a = await IniciarAsync();
        await a.ReceberAsync(TipoMensagem.Ola);

        await a.Servico.EnviarAsync(TipoMensagem.Iniciar, JsonHelper.Serializar(Parametros with { QuadrosPorSegundo = 500 }));

        var erro = Encoding.UTF8.GetString((await a.ReceberAsync(TipoMensagem.Erro)).Conteudo);
        Assert.Contains("Quadros por segundo", erro);
        Assert.Equal(2, await a.Execucao.WaitAsync(Limite));
    }

    [Fact]
    public async Task Helper_encerra_quando_o_servico_fecha_o_pipe()
    {
        var a = await IniciarAsync();
        await a.ReceberAsync(TipoMensagem.Ola);
        await a.Servico.EnviarAsync(TipoMensagem.Iniciar, JsonHelper.Serializar(Parametros));
        await a.ReceberAsync(TipoMensagem.QuadroVideo);

        await a.Servico.DisposeAsync();

        Assert.Equal(0, await a.Execucao.WaitAsync(Limite));
        await a.CanalHelper.DisposeAsync();
    }

    [Fact]
    public async Task Falha_na_captura_vira_aviso_e_o_helper_tenta_de_novo()
    {
        var tentativas = 0;
        var captura = new CapturaFalsa();
        await using var a = await IniciarAsync(abrirCaptura: _ =>
            Interlocked.Increment(ref tentativas) == 1 ? throw new CapturaIndisponivelException("Área de trabalho trocou.") : captura);

        await a.ReceberAsync(TipoMensagem.Ola);
        await a.Servico.EnviarAsync(TipoMensagem.Iniciar, JsonHelper.Serializar(Parametros));

        var erro = Encoding.UTF8.GetString((await a.ReceberAsync(TipoMensagem.Erro)).Conteudo);
        Assert.Contains("Área de trabalho trocou", erro);
        var quadro = QuadroVideo.Ler((await a.ReceberAsync(TipoMensagem.QuadroVideo)).Conteudo);
        Assert.True(quadro.Chave);
        Assert.Equal(2, tentativas);
    }

    [Fact]
    public async Task Sem_codificador_avisa_e_termina_com_codigo_3()
    {
        await using var a = await IniciarAsync(criarCodificador: (_, _, _, _) =>
            throw new CodificadorIndisponivelException("Sem Media Foundation."));

        await a.ReceberAsync(TipoMensagem.Ola);
        await a.Servico.EnviarAsync(TipoMensagem.Iniciar, JsonHelper.Serializar(Parametros));

        Assert.Contains("Sem Media Foundation", Encoding.UTF8.GetString((await a.ReceberAsync(TipoMensagem.Erro)).Conteudo));
        Assert.Equal(3, await a.Execucao.WaitAsync(Limite));
    }

    [Fact]
    public async Task Servico_que_so_manda_parar_encerra_sem_transmitir()
    {
        await using var a = await IniciarAsync();
        await a.ReceberAsync(TipoMensagem.Ola);

        await a.Servico.EnviarAsync(TipoMensagem.Parar, ReadOnlyMemory<byte>.Empty);

        Assert.Equal(0, await a.Execucao.WaitAsync(Limite));
        Assert.Equal(0, a.Codificador.Codificados);
    }

    [Theory]
    [InlineData]
    [InlineData("sessao-helper")]
    [InlineData("sessao-helper", "pipe-qualquer")]
    [InlineData("sessao-helper", "JpHelpDesk.Helper.0123456789abcdef0123456789abcdef", "extra")]
    public async Task Comando_com_argumentos_errados_nao_conecta_a_nada(params string[] argumentos)
    {
        Assert.Equal(1, await ComandoSessaoHelper.ExecutarAsync(argumentos));
    }

    [Fact]
    public async Task Comando_sem_servico_esperando_falha_com_codigo_1()
    {
        Assert.Equal(1, await ComandoSessaoHelper.ExecutarAsync(["sessao-helper", PipeHelper.NovoNome()]));
    }
    // ---------- Controle (parte 3) ----------

    private static readonly ParametrosTransmissao ParametrosControle = Parametros with { Controle = true };

    private static async Task<Ambiente> TransmitindoAsync(ParametrosTransmissao parametros)
    {
        var a = await IniciarAsync();
        await a.ReceberAsync(TipoMensagem.Ola);
        await a.Servico.EnviarAsync(TipoMensagem.Iniciar, JsonHelper.Serializar(parametros));
        await a.ReceberAsync(TipoMensagem.QuadroVideo);
        return a;
    }

    private static Task EnviarEntradaAsync(Ambiente a, EventoEntrada e) => a.Servico.EnviarAsync(TipoMensagem.Entrada, e.Serializar());

    [Fact]
    public async Task Sem_controle_a_barra_nao_tem_so_ver_e_entrada_e_ignorada()
    {
        await using var a = await TransmitindoAsync(Parametros);
        Assert.False(a.Barra!.TemSoVer);

        await EnviarEntradaAsync(a, EventoEntrada.Tecla(0x1E, true));
        await EnviarEntradaAsync(a, EventoEntrada.Mover(100, 100));
        await a.ReceberAsync(TipoMensagem.QuadroVideo); // helper seguiu normalmente

        Assert.Null(a.Injetor);
        await a.Servico.EnviarAsync(TipoMensagem.Parar, ReadOnlyMemory<byte>.Empty);
        Assert.Equal(0, await a.Execucao.WaitAsync(Limite));
    }

    [Fact]
    public async Task Com_controle_aplica_a_entrada_e_so_ver_desliga_solta_tudo_e_avisa_o_servico()
    {
        await using var a = await TransmitindoAsync(ParametrosControle);
        Assert.True(a.Barra!.TemSoVer);

        await EnviarEntradaAsync(a, EventoEntrada.Tecla(0x1E, true));
        await Esperar.AteAsync(() => a.Injetor!.Aplicados.Count == 1, Limite);

        a.Barra.ClicarSoVer();
        await a.ReceberAsync(TipoMensagem.ControleRetirado);
        Assert.True(a.Injetor!.Solturas >= 1);

        await EnviarEntradaAsync(a, EventoEntrada.Tecla(0x30, true));
        await a.ReceberAsync(TipoMensagem.QuadroVideo); // continua transmitindo
        await Task.Delay(100);
        Assert.Single(a.Injetor.Aplicados);

        await a.Servico.EnviarAsync(TipoMensagem.Parar, ReadOnlyMemory<byte>.Empty);
        Assert.Equal(0, await a.Execucao.WaitAsync(Limite));
    }

    [Fact]
    public async Task Fim_da_sessao_solta_tudo_antes_de_fechar_a_barra()
    {
        await using var a = await TransmitindoAsync(ParametrosControle);
        await EnviarEntradaAsync(a, EventoEntrada.Botao(BotaoMouse.Esquerdo, true, 10, 10));
        await Esperar.AteAsync(() => a.Injetor!.Aplicados.Count == 1, Limite);

        await a.Servico.EnviarAsync(TipoMensagem.Parar, ReadOnlyMemory<byte>.Empty);
        Assert.Equal(0, await a.Execucao.WaitAsync(Limite));

        Assert.True(a.Injetor!.Solturas >= 1);
        Assert.Equal("barra-fechada", a.Eventos.ToArray()[^1]);
    }

    [Fact]
    public async Task Evento_de_entrada_fora_do_formato_encerra_o_helper()
    {
        await using var a = await TransmitindoAsync(ParametrosControle);

        await a.Servico.EnviarAsync(TipoMensagem.Entrada, new byte[] { 4, 0, 1, 0, 0xFF, 0xFF, 0, 0 }); // scancode inexistente

        Assert.Equal(0, await a.Execucao.WaitAsync(Limite));
        Assert.Empty(a.Injetor!.Aplicados);
        Assert.Equal("barra-fechada", a.Eventos.ToArray()[^1]);
    }

    [Fact]
    public async Task Entrada_recusada_pelo_Windows_vira_um_unico_aviso()
    {
        await using var a = await TransmitindoAsync(ParametrosControle);
        a.Injetor!.Recusar = true;

        await EnviarEntradaAsync(a, EventoEntrada.Mover(1, 1));
        await EnviarEntradaAsync(a, EventoEntrada.Mover(2, 2));
        var erro = await a.ReceberAsync(TipoMensagem.Erro);

        Assert.Contains("recusou mouse/teclado", Encoding.UTF8.GetString(erro.Conteudo));
        await EnviarEntradaAsync(a, EventoEntrada.Mover(3, 3));
        await Esperar.AteAsync(() => a.Injetor.Aplicados.Count == 3, Limite);
        await a.Servico.EnviarAsync(TipoMensagem.Parar, ReadOnlyMemory<byte>.Empty);
        Assert.Equal(0, await a.Execucao.WaitAsync(Limite));

        // O que sobrou no pipe: quadros, nenhum segundo aviso.
        using var curto = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        try
        {
            while (await a.Servico.ReceberAsync(curto.Token) is { } m)
            {
                Assert.NotEqual(TipoMensagem.Erro, m.Tipo);
            }
        }
        catch (OperationCanceledException)
        {
            // fim do que havia para ler
        }
    }

    [Fact]
    public async Task Ponteiro_que_se_move_gera_quadro_mesmo_com_a_tela_parada()
    {
        await using var a = await TransmitindoAsync(Parametros);
        a.Captura.TelaMudando = false;
        await Task.Delay(200);
        var antes = a.Codificador.Codificados;
        await Task.Delay(200);
        Assert.Equal(antes, a.Codificador.Codificados); // parada: nada novo

        var forma = new FormaPonteiro(TipoFormaPonteiro.Colorido, 2, 2, 8, Enumerable.Repeat((byte)255, 16).ToArray());
        a.Captura.Ponteiro = new PonteiroTela(5, 5, forma);
        a.Captura.VersaoPonteiro++;

        await Esperar.AteAsync(() => a.Codificador.Codificados > antes, Limite);
        await a.Servico.EnviarAsync(TipoMensagem.Parar, ReadOnlyMemory<byte>.Empty);
        Assert.Equal(0, await a.Execucao.WaitAsync(Limite));
    }
}
