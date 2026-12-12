using System.Diagnostics;
using System.Runtime.InteropServices;
using HelpDesk.Agent.SessionHelper.Barra;
using HelpDesk.Agent.SessionHelper.Captura;
using HelpDesk.Agent.SessionHelper.Entrada;
using HelpDesk.Agent.SessionHelper.Ipc;

namespace HelpDesk.Agent.Tests.SessionHelper;

/// <summary>A barra de verdade (janela Win32) nesta sessão.</summary>
[Collection(nameof(CursorRealColecao))]
public partial class BarraSessaoTests
{
    private static BarraSessao Abrir(Action aoEncerrar)
    {
        Assert.SkipWhen(Process.GetCurrentProcess().SessionId == 0, "Sessão 0 não tem área de trabalho visível.");
        return new BarraSessao(new OpcoesBarra("Ana Técnica"), aoEncerrar);
    }

    [Fact]
    public void Barra_fica_visivel_por_cima_com_o_nome_do_tecnico_e_nao_fecha_por_alt_f4()
    {
        using var barra = Abrir(() => { });

        Assert.True(IsWindowVisible(barra.Janela));
        Assert.NotEqual(0, GetWindowLongPtrW(barra.Janela, GwlExStyle) & WsExTopmost);
        Assert.Contains("Ana Técnica está vendo esta tela", TextosDosFilhos(barra.Janela));

        // Alt+F4 / "fechar" vindo de outro programa: ignorado.
        SendMessageW(barra.Janela, WmClose, 0, 0);
        Assert.True(IsWindow(barra.Janela));
        Assert.True(IsWindowVisible(barra.Janela));
    }

    [Fact]
    public void Botao_encerrar_avisa_uma_vez_e_dispose_remove_a_janela()
    {
        var cliques = 0;
        var barra = Abrir(() => Interlocked.Increment(ref cliques));
        var janela = barra.Janela;
        var botao = FindWindowExW(janela, 0, "Button", "Encerrar");
        Assert.NotEqual(0, botao);

        SendMessageW(botao, BmClick, 0, 0);
        SendMessageW(botao, BmClick, 0, 0); // desabilitado após o primeiro clique

        Assert.Equal(1, cliques);
        barra.Dispose();
        Assert.False(IsWindow(janela));
    }

    [Fact]
    public void Sem_controle_nao_ha_botao_so_ver()
    {
        using var barra = Abrir(() => { });

        Assert.Equal(0, FindWindowExW(barra.Janela, 0, "Button", "Só ver"));
    }

    [Fact]
    public void Com_controle_diz_controlando_e_so_ver_tira_o_controle_uma_vez_sem_fechar_a_barra()
    {
        Assert.SkipWhen(Process.GetCurrentProcess().SessionId == 0, "Sessão 0 não tem área de trabalho visível.");
        var retiradas = 0;
        var encerradas = 0;
        using var barra = new BarraSessao(new OpcoesBarra("Ana Técnica"), () => encerradas++, () => Interlocked.Increment(ref retiradas));
        Assert.Contains("Ana Técnica está CONTROLANDO esta tela", TextosDosFilhos(barra.Janela));

        var soVer = FindWindowExW(barra.Janela, 0, "Button", "Só ver");
        Assert.NotEqual(0, soVer);
        SendMessageW(soVer, BmClick, 0, 0);
        SendMessageW(soVer, BmClick, 0, 0);

        Assert.Equal(1, retiradas);
        Assert.Equal(0, encerradas);
        Assert.False(IsWindowVisible(soVer));
        Assert.Contains("Ana Técnica está vendo esta tela", TextosDosFilhos(barra.Janela));
        Assert.Equal("Acesso remoto: Ana Técnica está vendo esta tela", barra.Texto);
        Assert.True(IsWindowVisible(barra.Janela)); // a sessão continua, com a barra
    }

    [Fact]
    public void Clique_de_mouse_de_verdade_no_so_ver_tira_o_controle()
    {
        // Os outros testes usam BM_CLICK (mensagem direta ao botão). Este usa SendInput, como o clique físico do usuário
        // e como o mouse do técnico chega pelo helper.
        Assert.SkipWhen(Process.GetCurrentProcess().SessionId == 0, "Sessão 0 não tem área de trabalho visível.");
        var retiradas = 0;
        using var barra = new BarraSessao(new OpcoesBarra("Ana Técnica"), () => { }, () => Interlocked.Increment(ref retiradas));
        var soVer = FindWindowExW(barra.Janela, 0, "Button", "Só ver");
        Assert.True(GetWindowRect(soVer, out var r));
        var monitor = CapturaTela.Monitores().First(m => m.Principal);
        ushort X(int px) => (ushort)((px - monitor.X) * 65535L / (monitor.Largura - 1));
        ushort Y(int py) => (ushort)((py - monitor.Y) * 65535L / (monitor.Altura - 1));
        var (cx, cy) = (X((r.Esquerda + r.Direita) / 2), Y((r.Topo + r.Baixo) / 2));
        Assert.True(GetCursorPos(out var original));
        using var injetor = new InjetorEntrada(monitor);
        try
        {
            Assert.True(injetor.Aplicar(EventoEntrada.Mover(cx, cy)));
            Thread.Sleep(100);
            Assert.True(injetor.Aplicar(EventoEntrada.Botao(BotaoMouse.Esquerdo, true, cx, cy)));
            Thread.Sleep(50);
            Assert.True(injetor.Aplicar(EventoEntrada.Botao(BotaoMouse.Esquerdo, false, cx, cy)));

            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref retiradas) == 1, 3000), "o clique de mouse no Só ver não teve efeito");
            Assert.Equal("Acesso remoto: Ana Técnica está vendo esta tela", barra.Texto);
        }
        finally
        {
            SetCursorPos(original.X, original.Y);
        }
    }

    [Fact]
    public void Nao_assistido_diz_na_barra_que_foi_sem_pedir_licenca()
    {
        Assert.SkipWhen(Process.GetCurrentProcess().SessionId == 0, "Sessão 0 não tem área de trabalho visível.");
        using var barra = new BarraSessao(new OpcoesBarra("Ana Técnica", NaoAssistido: true), () => { }, () => { });

        Assert.Equal("Acesso remoto NÃO ASSISTIDO (sem pedir licença): Ana Técnica está CONTROLANDO esta tela", barra.Texto);
        Assert.Contains(barra.Texto, TextosDosFilhos(barra.Janela));
        Assert.NotEqual(0, FindWindowExW(barra.Janela, 0, "Button", "Encerrar"));
        Assert.NotEqual(0, FindWindowExW(barra.Janela, 0, "Button", "Só ver"));
    }

    // ---------- Área de trabalho (ADR-018, 4b) ----------

    [Fact]
    public void Barra_criada_numa_area_de_trabalho_aberta_aparece_la_e_muda_para_so_vendo_quando_outra_barra_tira_o_controle()
    {
        Assert.SkipWhen(Process.GetCurrentProcess().SessionId == 0, "Sessão 0 não tem área de trabalho visível.");
        var area = AreaTrabalhoEntrada.Abrir(out var nome);
        Assert.SkipWhen(area == 0, "Área de trabalho de entrada indisponível (tela bloqueada?).");
        Assert.Equal("Default", nome);

        var retiradas = 0;
        using var barra = new BarraSessao(new OpcoesBarra("Ana Técnica"), () => { }, () => Interlocked.Increment(ref retiradas), area);
        Assert.True(IsWindowVisible(barra.Janela));
        Assert.Contains("Ana Técnica está CONTROLANDO esta tela", TextosDosFilhos(barra.Janela));

        barra.MostrarSemControle();

        var soVer = FindWindowExW(barra.Janela, 0, "Button", "Só ver");
        var limite = DateTime.UtcNow.AddSeconds(5);
        while (IsWindowVisible(soVer) && DateTime.UtcNow < limite)
        {
            Thread.Sleep(20);
        }
        Assert.False(IsWindowVisible(soVer));
        Assert.Contains("Ana Técnica está vendo esta tela", TextosDosFilhos(barra.Janela));
        Assert.Equal(0, retiradas); // só a barra clicada avisa o serviço
    }

    [Fact]
    public void Area_de_trabalho_de_entrada_e_a_desta_sessao_e_seguir_nao_troca_quando_ja_esta_nela()
    {
        Assert.SkipWhen(Process.GetCurrentProcess().SessionId == 0, "Sessão 0 não tem área de trabalho visível.");
        var nome = AreaTrabalhoEntrada.NomeAtual();
        Assert.SkipWhen(nome is null, "Área de trabalho de entrada indisponível (tela bloqueada?).");

        Assert.Equal("Default", nome);
        Assert.Equal("Default", AreaTrabalhoEntrada.NomeDaThread());
        Assert.False(AreaTrabalhoEntrada.Seguir());

        // Uma thread nova começa na área de trabalho do processo e também não precisa trocar.
        var trocou = true;
        var thread = new Thread(() => trocou = AreaTrabalhoEntrada.Seguir());
        thread.Start();
        thread.Join();
        Assert.False(trocou);
    }

    private static string TextosDosFilhos(nint janela)
    {
        var textos = new List<string>();
        nint filho = 0;
        while ((filho = FindWindowExW(janela, filho, null, null)) != 0)
        {
            var buffer = new char[256];
            var n = GetWindowTextW(filho, buffer, buffer.Length);
            textos.Add(new string(buffer, 0, n));
        }
        return string.Join(" | ", textos);
    }

    private const int GwlExStyle = -20;
    private const nint WsExTopmost = 0x8;
    private const uint WmClose = 0x10, BmClick = 0xF5;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint janela);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(nint janela);

    [LibraryImport("user32.dll")]
    private static partial nint GetWindowLongPtrW(nint janela, int indice);

    private struct Retangulo
    {
        public int Esquerda, Topo, Direita, Baixo;
    }

    private struct Ponto
    {
        public int X, Y;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint janela, out Retangulo retangulo);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out Ponto ponto);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetCursorPos(int x, int y);

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageW(nint janela, uint mensagem, nint wParam, nint lParam);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowExW(nint pai, nint depoisDe, string? classe, string? titulo);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetWindowTextW(nint janela, [Out] char[] texto, int maximo);
}

/// <summary>Testes que movem e clicam com o cursor real: um de cada vez, nunca em paralelo com outros.</summary>
[CollectionDefinition(nameof(CursorRealColecao), DisableParallelization = true)]
public class CursorRealColecao;
