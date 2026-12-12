using System.Diagnostics;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Sistema;
using HelpDesk.Agent.Management;

namespace HelpDesk.Agent.Tests.Management;

/// <summary>
/// Arquivos de verdade no Windows (ADR-020, parte 5b), numa pasta temporária: formato dos caminhos, pastas protegidas
/// (inclusive por atalho de pasta), leitura, gravação só de arquivo novo e arquivo parcial.
/// </summary>
public sealed class ArquivosWindowsTests : IDisposable
{
    private readonly string _raiz = Directory.CreateTempSubdirectory("jpagent-arq-").FullName;
    private readonly string _protegida;
    private readonly string _semGravacao;
    private readonly ArquivosWindows _arquivos;

    public ArquivosWindowsTests()
    {
        _protegida = Directory.CreateDirectory(Path.Combine(_raiz, "protegida")).FullName;
        _semGravacao = Directory.CreateDirectory(Path.Combine(_raiz, "so-leitura")).FullName;
        File.WriteAllText(Path.Combine(_protegida, "segredo.txt"), "não sai daqui");
        File.WriteAllText(Path.Combine(_semGravacao, "pode-ler.txt"), "leitura ok");
        _arquivos = new ArquivosWindows([_protegida], [_semGravacao]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("pasta\\relativa")]
    [InlineData(@"\\servidor\c$\Users")]
    [InlineData(@"\\?\C:\Windows")]
    [InlineData(@"\\.\PhysicalDrive0")]
    [InlineData(@"C:\Users\..\Windows")]
    [InlineData(@"C:\Users\.\x")]
    [InlineData(@"C:\x.txt:fluxo")]
    [InlineData(@"C:\Users\*")]
    [InlineData(@"C:\pasta.\x")]
    [InlineData(@"C:\pasta \x")]
    [InlineData("C:\\a\u0001b")]
    public void Caminhos_fora_do_formato_sao_recusados(string caminho)
    {
        Assert.Throws<ArquivoRecusadoException>(() => ArquivosWindows.Normalizar(caminho));
    }

    [Fact]
    public void Caminhos_validos_sao_normalizados()
    {
        Assert.Equal(@"C:\", ArquivosWindows.Normalizar("C:"));
        Assert.Equal(@"c:\Users\Public", ArquivosWindows.Normalizar("c:/Users/Public"));
        Assert.Equal(@"C:\Users\Public\", ArquivosWindows.Normalizar(@"C:\Users\\Public\"));
    }

    [Fact]
    public void Lista_pastas_primeiro_com_tamanho_e_o_caminho_de_verdade()
    {
        var pasta = Directory.CreateDirectory(Path.Combine(_raiz, "lista")).FullName;
        File.WriteAllBytes(Path.Combine(pasta, "b.bin"), new byte[1234]);
        File.WriteAllText(Path.Combine(pasta, "a.txt"), "x");
        Directory.CreateDirectory(Path.Combine(pasta, "z-sub"));

        var lida = _arquivos.ListarPasta(pasta, LimitesArquivos.MaximoItensPasta);

        Assert.Equal(pasta, lida.Caminho, ignoreCase: true);
        Assert.Equal(["z-sub", "a.txt", "b.bin"], lida.Itens.Select(i => i.Nome));
        Assert.True(lida.Itens[0].Pasta);
        Assert.Null(lida.Itens[0].TamanhoBytes);
        Assert.Equal(1234, lida.Itens[2].TamanhoBytes);
        Assert.NotNull(lida.Itens[2].ModificadoEm);
        Assert.Equal(0, lida.Omitidos);

        var cortada = _arquivos.ListarPasta(pasta, 2);
        Assert.Equal(2, cortada.Itens.Count);
        Assert.Equal(1, cortada.Omitidos);
    }

    [Fact]
    public void Unidades_incluem_a_do_sistema()
    {
        var sistema = Path.GetPathRoot(Environment.SystemDirectory)!;

        Assert.Contains(_arquivos.ListarUnidades(), u => u.Pasta && string.Equals(u.Nome, sistema, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Pasta_protegida_nao_e_listada_nem_lida()
    {
        Assert.Throws<ArquivoRecusadoException>(() => _arquivos.ListarPasta(_protegida, 10));
        Assert.Throws<ArquivoRecusadoException>(() => _arquivos.AbrirLeitura(Path.Combine(_protegida, "segredo.txt")));
        Assert.Throws<ArquivoRecusadoException>(() => _arquivos.CriarParcial(Path.Combine(_protegida, "novo.txt"), 1));
    }

    [Fact]
    public void Atalho_de_pasta_para_a_protegida_tambem_e_recusado()
    {
        // Junção (mklink /J) não exige administrador: é o desvio mais simples que alguém tentaria.
        var atalho = Path.Combine(_raiz, "atalho");
        CriarJuncao(atalho, _protegida);

        Assert.Throws<ArquivoRecusadoException>(() => _arquivos.ListarPasta(atalho, 10));
        Assert.Throws<ArquivoRecusadoException>(() => _arquivos.AbrirLeitura(Path.Combine(atalho, "segredo.txt")));
        Assert.Throws<ArquivoRecusadoException>(() => _arquivos.CriarParcial(Path.Combine(atalho, "novo.txt"), 1));
        Assert.Equal(["segredo.txt"], Directory.GetFiles(_protegida).Select(Path.GetFileName));
    }

    [Fact]
    public void Leitura_devolve_o_caminho_de_verdade_o_tamanho_e_os_bytes()
    {
        var caminho = Path.Combine(_semGravacao, "pode-ler.txt");

        using var aberto = _arquivos.AbrirLeitura(caminho);

        Assert.Equal(caminho, aberto.Caminho, ignoreCase: true);
        Assert.Equal(10, aberto.TamanhoBytes);
        Assert.Null(aberto.CaminhoParcial);
        Assert.Equal("leitura ok", new StreamReader(aberto.Fluxo).ReadToEnd());
    }

    [Fact]
    public void Arquivo_em_uso_por_outro_programa_tambem_pode_ser_lido()
    {
        var caminho = Path.Combine(_raiz, "em-uso.log");
        using var outro = new FileStream(caminho, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite);
        outro.Write("linha"u8);
        outro.Flush();

        using var aberto = _arquivos.AbrirLeitura(caminho);

        Assert.Equal(5, aberto.TamanhoBytes);
    }

    [Fact]
    public void Gravacao_vai_para_um_parcial_e_so_ganha_o_nome_ao_concluir()
    {
        var final = Path.Combine(_raiz, "recebido.txt");

        var parcial = _arquivos.CriarParcial(final, 5);
        parcial.Fluxo.Write("olá!"u8);

        Assert.False(File.Exists(final));
        Assert.True(File.Exists(parcial.CaminhoParcial));
        Assert.EndsWith(ArquivosWindows.SufixoParcial, parcial.CaminhoParcial);

        Assert.Equal(final, _arquivos.Concluir(parcial), ignoreCase: true);
        Assert.Equal("olá!", File.ReadAllText(final));
        Assert.False(File.Exists(parcial.CaminhoParcial));
    }

    [Fact]
    public void Descartar_apaga_o_parcial()
    {
        var parcial = _arquivos.CriarParcial(Path.Combine(_raiz, "desistido.txt"), 3);
        parcial.Fluxo.Write("abc"u8);

        _arquivos.Descartar(parcial);

        Assert.False(File.Exists(parcial.CaminhoParcial));
        Assert.False(File.Exists(Path.Combine(_raiz, "desistido.txt")));
    }

    [Fact]
    public void Gravacao_nunca_sobrescreve()
    {
        var existente = Path.Combine(_raiz, "existe.txt");
        File.WriteAllText(existente, "original");

        var erro = Assert.Throws<ArquivoRecusadoException>(() => _arquivos.CriarParcial(existente, 1));

        Assert.Contains("não sobrescreve", erro.Message);
        Assert.Equal("original", File.ReadAllText(existente));
    }

    [Fact]
    public void Arquivo_criado_por_outro_durante_o_envio_nao_e_sobrescrito()
    {
        var final = Path.Combine(_raiz, "corrida.txt");
        var parcial = _arquivos.CriarParcial(final, 1);
        parcial.Fluxo.Write("n"u8);
        File.WriteAllText(final, "de outro");

        Assert.Throws<ArquivoRecusadoException>(() => _arquivos.Concluir(parcial));

        Assert.Equal("de outro", File.ReadAllText(final));
        Assert.False(File.Exists(parcial.CaminhoParcial));
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("nul.txt")]
    [InlineData("com1.log")]
    [InlineData("x" + ArquivosWindows.SufixoParcial)]
    public void Nomes_reservados_sao_recusados(string nome)
    {
        Assert.Throws<ArquivoRecusadoException>(() => _arquivos.CriarParcial(Path.Combine(_raiz, nome), 1));
    }

    [Fact]
    public void Gravacao_respeita_as_pastas_sem_gravacao_e_o_limite_de_tamanho()
    {
        Assert.Throws<ArquivoRecusadoException>(() => _arquivos.CriarParcial(Path.Combine(_semGravacao, "novo.txt"), 1));
        Assert.Throws<ArquivoRecusadoException>(() => _arquivos.CriarParcial(Path.Combine(_raiz, "grande.bin"), LimitesArquivos.MaximoBytes + 1));
        Assert.Throws<ArquivoRecusadoException>(() => _arquivos.CriarParcial(_raiz + "\\", 1));
        Assert.Empty(Directory.GetFiles(_semGravacao, "*" + ArquivosWindows.SufixoParcial));
    }

    [Fact]
    public void Leitura_acima_do_limite_e_recusada()
    {
        var grande = Path.Combine(_raiz, "grande.bin");
        using (var f = File.Create(grande))
        {
            f.SetLength(LimitesArquivos.MaximoBytes + 1); // arquivo esparso: não ocupa 100 MB de verdade
        }

        var erro = Assert.Throws<ArquivoRecusadoException>(() => _arquivos.AbrirLeitura(grande));
        Assert.Contains("100 MB", erro.Message);
    }

    [Fact]
    public void Caminho_inexistente_e_arquivo_como_pasta_dao_erros_claros()
    {
        Assert.Throws<DirectoryNotFoundException>(() => _arquivos.ListarPasta(Path.Combine(_raiz, "nao-existe"), 10));
        Assert.Throws<FileNotFoundException>(() => _arquivos.AbrirLeitura(Path.Combine(_raiz, "nao-existe.txt")));
        Assert.Throws<ArquivoRecusadoException>(() => _arquivos.ListarPasta(Path.Combine(_semGravacao, "pode-ler.txt"), 10));
    }

    [Fact]
    public void Regras_do_servico_protegem_os_dados_do_agente_o_registro_e_a_pasta_do_windows()
    {
        var dados = Directory.CreateDirectory(Path.Combine(_raiz, "dados-agente")).FullName;
        var servico = ArquivosWindows.ParaOServico(dados);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        Assert.Throws<ArquivoRecusadoException>(() => servico.ListarPasta(dados, 10));
        Assert.Throws<ArquivoRecusadoException>(() => servico.ListarPasta(Path.Combine(windows, "System32", "config"), 10));
        Assert.Throws<ArquivoRecusadoException>(() => servico.CriarParcial(Path.Combine(windows, "Temp", "jpagent-teste.txt"), 1));
        Assert.Throws<ArquivoRecusadoException>(() => servico.CriarParcial(Path.Combine(AppContext.BaseDirectory, "jpagent-teste.txt"), 1));
        Assert.NotEmpty(servico.ListarPasta(windows, 10).Itens); // ler a pasta do Windows continua permitido
    }

    private static void CriarJuncao(string atalho, string destino)
    {
        using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{atalho}\" \"{destino}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true
        })!;
        mklink.WaitForExit();
        Assert.Equal(0, mklink.ExitCode);
    }

    public void Dispose()
    {
        // A junção é apagada como pasta vazia (sem entrar no destino).
        var atalho = Path.Combine(_raiz, "atalho");
        if (Directory.Exists(atalho))
        {
            Directory.Delete(atalho);
        }

        Directory.Delete(_raiz, recursive: true);
    }
}
