using System.Text;
using HelpDesk.Agent.Service.Instalacao;
using HelpDesk.Agent.SessionHelper;
using HelpDesk.Agent.SessionHelper.Captura;
using HelpDesk.Agent.SessionHelper.Codificacao;
using HelpDesk.Agent.SessionHelper.Ipc;

namespace HelpDesk.Agent.Tests.SessionHelper;

/// <summary>Laço do helper com captura e codificador falsos, falando pelo pipe de verdade.</summary>
public class HelperSessaoTests
{
    private static readonly TimeSpan Limite = TimeSpan.FromSeconds(10);
    private static readonly ParametrosTransmissao Parametros = new(0, 1920, 30, 1000);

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

    private static async Task<Ambiente> IniciarAsync(Func<int, int, int, int, ICodificadorVideo>? criarCodificador = null, Func<int, ICapturaTela>? abrirCaptura = null)
    {
        var nome = PipeHelper.NovoNome();
        var servidor = PipeHelper.CriarServidor(nome);
        var aceitar = PipeHelper.AguardarHelperAsync(servidor, Environment.ProcessId, Limite, CancellationToken.None);
        var canalHelper = await PipeHelper.ConectarAsync(nome, Limite, CancellationToken.None);
        var servico = await aceitar;

        var captura = new CapturaFalsa();
        var codificador = new CodificadorFalso();
        var recursos = new RecursosHelper(
            () => [new MonitorSessao(0, @"\\.\DISPLAY1", 0, 0, 64, 48, true)],
            abrirCaptura ?? (_ => captura),
            criarCodificador ?? ((l, a, _, _) =>
            {
                codificador.Criados.Add((l, a));
                return codificador;
            }),
            TimeProvider.System);

        var execucao = Task.Run(() => new HelperSessao(canalHelper, recursos).ExecutarAsync(CancellationToken.None));
        return new Ambiente { Servico = servico, CanalHelper = canalHelper, Execucao = execucao, Captura = captura, Codificador = codificador };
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
}
