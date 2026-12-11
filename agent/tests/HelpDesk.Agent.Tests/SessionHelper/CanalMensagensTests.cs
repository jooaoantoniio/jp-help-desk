using System.Buffers.Binary;
using HelpDesk.Agent.SessionHelper.Ipc;

namespace HelpDesk.Agent.Tests.SessionHelper;

public class CanalMensagensTests
{
    private static readonly TimeSpan Limite = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Servico_e_helper_trocam_mensagens_pelo_pipe_e_o_PID_confere()
    {
        var nome = PipeHelper.NovoNome();
        await using var servidor = PipeHelper.CriarServidor(nome);
        var aceitar = PipeHelper.AguardarHelperAsync(servidor, Environment.ProcessId, Limite, CancellationToken.None);

        await using var helper = await PipeHelper.ConectarAsync(nome, Limite, CancellationToken.None);
        await using var servico = await aceitar;

        // Cada lado lê enquanto o outro escreve, como no uso real (um laço de leitura por lado).
        var recebendoServico = servico.ReceberAsync();
        var recebendoHelper = helper.ReceberAsync();
        var quadro = new QuadroVideo(123_456, true, new byte[] { 0, 0, 0, 1, 0x65, 1, 2, 3 });
        await helper.EnviarAsync(TipoMensagem.QuadroVideo, quadro.Serializar());
        await servico.EnviarAsync(TipoMensagem.PedirQuadroChave, ReadOnlyMemory<byte>.Empty);

        var recebido = await recebendoServico.WaitAsync(Limite);
        Assert.Equal(TipoMensagem.QuadroVideo, recebido!.Value.Tipo);
        var lido = QuadroVideo.Ler(recebido.Value.Conteudo);
        Assert.Equal(123_456, lido.Horario100ns);
        Assert.True(lido.Chave);
        Assert.Equal(quadro.AnnexB.ToArray(), lido.AnnexB.ToArray());

        var comando = await recebendoHelper.WaitAsync(Limite);
        Assert.Equal(TipoMensagem.PedirQuadroChave, comando!.Value.Tipo);
        Assert.Empty(comando.Value.Conteudo);
    }

    [Fact]
    public async Task Servico_recusa_processo_que_nao_e_o_helper_que_abriu()
    {
        var nome = PipeHelper.NovoNome();
        await using var servidor = PipeHelper.CriarServidor(nome);
        var aceitar = PipeHelper.AguardarHelperAsync(servidor, pidEsperado: Environment.ProcessId + 1, Limite, CancellationToken.None);

        await using var intruso = await PipeHelper.ConectarAsync(nome, Limite, CancellationToken.None);

        await Assert.ThrowsAsync<ClienteNaoAutorizadoException>(() => aceitar);
        Assert.False(servidor.IsConnected);
    }

    [Fact]
    public async Task Segundo_servidor_com_o_mesmo_nome_falha()
    {
        // FirstPipeInstance: ninguém "sequestra" o nome criando o pipe antes ou junto com o serviço.
        var nome = PipeHelper.NovoNome();
        await using var servidor = PipeHelper.CriarServidor(nome);

        Assert.ThrowsAny<IOException>(() => PipeHelper.CriarServidor(nome));
    }

    [Fact]
    public async Task Helper_desiste_se_o_servico_nao_atender()
    {
        await Assert.ThrowsAsync<TimeoutException>(() =>
            PipeHelper.ConectarAsync(PipeHelper.NovoNome(), TimeSpan.FromMilliseconds(300), CancellationToken.None));
    }

    [Fact]
    public async Task Servico_desiste_se_o_helper_nao_conectar()
    {
        await using var servidor = PipeHelper.CriarServidor(PipeHelper.NovoNome());

        await Assert.ThrowsAsync<TimeoutException>(() =>
            PipeHelper.AguardarHelperAsync(servidor, null, TimeSpan.FromMilliseconds(300), CancellationToken.None));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("JpHelpDesk.Helper.")]
    [InlineData("JpHelpDesk.Helper.0123456789abcdef0123456789ABCDEF")]
    [InlineData("JpHelpDesk.Helper.0123456789abcdef0123456789abcde")]
    [InlineData("OutroPipe.0123456789abcdef0123456789abcdef")]
    [InlineData(@"..\..\pipe\JpHelpDesk.Helper.0123456789abcdef0123456789abcdef")]
    public void Nome_de_pipe_fora_do_padrao_e_recusado(string? nome)
    {
        Assert.False(PipeHelper.NomeValido(nome));
    }

    [Fact]
    public void Nome_novo_e_aleatorio_e_valido()
    {
        var a = PipeHelper.NovoNome();
        var b = PipeHelper.NovoNome();

        Assert.True(PipeHelper.NomeValido(a));
        Assert.NotEqual(a, b);
    }

    [Fact]
    public async Task Tamanho_acima_do_limite_e_recusado_sem_alocar()
    {
        var cabecalho = new byte[5];
        cabecalho[0] = (byte)TipoMensagem.QuadroVideo;
        BinaryPrimitives.WriteInt32LittleEndian(cabecalho.AsSpan(1), int.MaxValue);
        await using var canal = new CanalMensagens(new MemoryStream(cabecalho), tamanhoMaximo: 1024);

        await Assert.ThrowsAsync<InvalidDataException>(() => canal.ReceberAsync());
    }

    [Fact]
    public async Task Tipo_desconhecido_e_recusado()
    {
        await using var canal = new CanalMensagens(new MemoryStream([99, 0, 0, 0, 0]));

        await Assert.ThrowsAsync<InvalidDataException>(() => canal.ReceberAsync());
    }

    [Fact]
    public async Task Canal_fechado_no_meio_da_mensagem_e_erro_e_fechado_entre_mensagens_e_fim()
    {
        await using var cortado = new CanalMensagens(new MemoryStream([(byte)TipoMensagem.Erro, 10, 0, 0, 0, 1, 2]));
        await Assert.ThrowsAsync<EndOfStreamException>(() => cortado.ReceberAsync());

        await using var vazio = new CanalMensagens(new MemoryStream());
        Assert.Null(await vazio.ReceberAsync());
    }

    [Fact]
    public async Task Envio_acima_do_limite_e_recusado()
    {
        await using var canal = new CanalMensagens(new MemoryStream(), tamanhoMaximo: 10);

        await Assert.ThrowsAsync<ArgumentException>(() => canal.EnviarAsync(TipoMensagem.Erro, new byte[11]));
    }

    [Theory]
    [InlineData(0, 1920, 15, 2500, true)]
    [InlineData(-1, 1920, 15, 2500, false)]
    [InlineData(0, 100, 15, 2500, false)]
    [InlineData(0, 1920, 0, 2500, false)]
    [InlineData(0, 1920, 61, 2500, false)]
    [InlineData(0, 1920, 15, 50, false)]
    public void Parametros_de_transmissao_sao_validados(int monitor, int largura, int qps, int kbps, bool valido)
    {
        Assert.Equal(valido, new ParametrosTransmissao(monitor, largura, qps, kbps, "Ana Técnica").Validar() is null);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Transmissao_sem_nome_do_tecnico_e_recusada(string? nome)
    {
        Assert.Contains("nome do técnico", ParametrosTransmissao.Padrao(nome!).Validar());
        Assert.NotNull((ParametrosTransmissao.Padrao("Ana") with { NomeTecnico = new string('a', 101) }).Validar());
    }
}
