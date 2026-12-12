using System.Diagnostics;
using System.Runtime.InteropServices;
using HelpDesk.Agent.RemoteAccess;
using HelpDesk.Agent.SessionHelper.Entrada;
using HelpDesk.Agent.SessionHelper.Ipc;

namespace HelpDesk.Agent.Tests.SessionHelper;

/// <summary>Formato dos eventos de entrada, tradução do navegador, tabela de teclas e coordenadas.</summary>
[Collection(nameof(CursorRealColecao))]
public partial class EntradaTests
{
    // ---------- Evento binário (serviço → helper) ----------

    public static TheoryData<EventoEntrada> Validos =>
    [
        EventoEntrada.Mover(0, 65535),
        EventoEntrada.Botao(BotaoMouse.Direito, true, 100, 200),
        EventoEntrada.Roda(-360, horizontal: false),
        EventoEntrada.Roda(120, horizontal: true),
        EventoEntrada.Tecla(0x1E, true),
        EventoEntrada.Tecla(Teclado.Estendida | 0x4B, false),
        EventoEntrada.SoltarTudo(),
    ];

    [Theory]
    [MemberData(nameof(Validos))]
    public void Evento_vai_e_volta_pelo_formato_binario(EventoEntrada evento)
    {
        Assert.Equal(EventoEntrada.Tamanho, evento.Serializar().Length);
        Assert.Equal(evento, EventoEntrada.Ler(evento.Serializar()));
    }

    [Theory]
    [InlineData(new byte[] { 1, 0, 0, 0, 0, 0, 0 })]           // curto
    [InlineData(new byte[] { 9, 0, 0, 0, 0, 0, 0, 0 })]        // tipo desconhecido
    [InlineData(new byte[] { 2, 7, 1, 0, 0, 0, 0, 0 })]        // botão inexistente
    [InlineData(new byte[] { 4, 0, 1, 0, 0x34, 0x12, 0, 0 })]  // scancode fora da tabela
    [InlineData(new byte[] { 3, 0, 0, 0, 0, 0, 0, 0 })]        // roda com delta 0
    [InlineData(new byte[] { 3, 0, 0, 0, 0x10, 0x27, 0, 0 })]  // roda de 10000
    [InlineData(new byte[] { 1, 0, 2, 0, 0, 0, 0, 0 })]        // "pressionado" que não é 0/1
    [InlineData(new byte[] { 1, 0, 0, 5, 0, 0, 0, 0 })]        // byte reservado usado
    public void Evento_fora_do_formato_e_recusado(byte[] bytes) =>
        Assert.Throws<InvalidDataException>(() => EventoEntrada.Ler(bytes));

    // ---------- Mensagens do navegador ----------

    [Fact]
    public void Mensagens_validas_do_navegador_viram_eventos()
    {
        Assert.Equal(EventoEntrada.Mover(32768, 0), ProtocoloEntrada.Ler("""{"t":"m","x":0.5,"y":0}"""));
        Assert.Equal(EventoEntrada.Botao(BotaoMouse.Meio, false, 65535, 65535), ProtocoloEntrada.Ler("""{"t":"b","b":1,"d":false,"x":1,"y":1}"""));
        Assert.Equal(EventoEntrada.Roda(-120, false), ProtocoloEntrada.Ler("""{"t":"w","d":-120,"h":false}"""));
        Assert.Equal(EventoEntrada.Tecla(0x73, true), ProtocoloEntrada.Ler("""{"t":"k","c":"IntlRo","d":true}"""));
        Assert.Equal(EventoEntrada.SoltarTudo(), ProtocoloEntrada.Ler("""{"t":"r"}"""));
    }

    [Theory]
    [InlineData("")]
    [InlineData("não é json")]
    [InlineData("[1,2]")]
    [InlineData("""{"x":0.5}""")]
    [InlineData("""{"t":"m","x":-0.1,"y":0}""")]
    [InlineData("""{"t":"m","x":"0.5","y":0}""")]
    [InlineData("""{"t":"m","x":0.5}""")]
    [InlineData("""{"t":"b","b":3,"d":true,"x":0,"y":0}""")]
    [InlineData("""{"t":"b","b":0,"d":1,"x":0,"y":0}""")]
    [InlineData("""{"t":"w","d":0,"h":false}""")]
    [InlineData("""{"t":"w","d":5000,"h":false}""")]
    [InlineData("""{"t":"w","d":120}""")]
    [InlineData("""{"t":"k","c":"Pause","d":true}""")]
    [InlineData("""{"t":"k","c":"keya","d":true}""")]
    [InlineData("""{"t":"k","c":"KeyA"}""")]
    [InlineData("""{"t":"cmd","c":"format c:"}""")]
    public void Mensagens_fora_do_formato_sao_descartadas(string mensagem) => Assert.Null(ProtocoloEntrada.Ler(mensagem));

    [Fact]
    public void Mensagem_grande_demais_e_descartada_sem_ser_lida()
    {
        var grande = """{"t":"r","lixo":" """ + new string('x', ProtocoloEntrada.TamanhoMaximo) + "\"}";
        Assert.Null(ProtocoloEntrada.Ler(grande));
    }

    // ---------- Teclas ----------

    [Theory]
    [InlineData("KeyA", 0x1E)]
    [InlineData("Digit1", 0x02)]
    [InlineData("Semicolon", 0x27)]   // "ç" no ABNT2
    [InlineData("IntlRo", 0x73)]      // "/?" no ABNT2
    [InlineData("NumpadComma", 0x7E)] // "." do teclado numérico ABNT2
    [InlineData("ControlRight", 0xE01D)]
    [InlineData("ArrowLeft", 0xE04B)]
    [InlineData("MetaLeft", 0xE05B)]
    public void Tecla_fisica_vira_scancode(string codigo, int scancode)
    {
        Assert.Equal((ushort)scancode, Teclado.Scancode(codigo));
        Assert.True(Teclado.ScancodeValido((ushort)scancode));
    }

    [Fact]
    public void Tabela_nao_tem_scancodes_repetidos()
    {
        Assert.Equal(Teclado.Quantidade, Enumerable.Range(0, 0x10000).Count(s => Teclado.ScancodeValido((ushort)s)));
    }

    // ---------- Coordenadas ----------

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(65535, 65535, 65535, 65535)]
    public void Monitor_unico_ocupa_toda_a_area_virtual(int x, int y, int dx, int dy)
    {
        var monitor = new MonitorSessao(0, "M1", 0, 0, 1920, 1080, true);
        Assert.Equal((dx, dy), InjetorEntrada.Absoluto((ushort)x, (ushort)y, monitor, (0, 0, 1920, 1080)));
    }

    [Fact]
    public void Segundo_monitor_a_direita_cai_na_metade_direita_da_area_virtual()
    {
        // Dois monitores 1920x1080 lado a lado; transmitindo o da direita.
        var direita = new MonitorSessao(1, "M2", 1920, 0, 1920, 1080, false);
        var (dx, _) = InjetorEntrada.Absoluto(0, 0, direita, (0, 0, 3840, 1080));
        var (dxFim, _) = InjetorEntrada.Absoluto(65535, 0, direita, (0, 0, 3840, 1080));

        Assert.InRange(dx, 32760, 32790);  // pixel 1920 de 3840 (≈ 65535 / 2)
        Assert.Equal(65535, dxFim);
    }

    [Fact]
    public void Monitor_a_esquerda_do_principal_tem_coordenada_negativa_e_funciona()
    {
        var esquerda = new MonitorSessao(1, "M2", -1280, 0, 1280, 1024, false);
        Assert.Equal((0, 0), InjetorEntrada.Absoluto(0, 0, esquerda, (-1280, 0, 3200, 1080)));
    }

    /// <summary>
    /// SendInput de verdade: move o ponteiro desta sessão e confere com GetCursorPos (depois devolve onde estava).
    /// </summary>
    [Fact]
    public void Injetor_real_move_o_ponteiro_para_o_ponto_pedido()
    {
        Assert.SkipWhen(Process.GetCurrentProcess().SessionId == 0, "Sessão 0 não tem área de trabalho.");
        var principal = HelpDesk.Agent.SessionHelper.Captura.CapturaTela.Monitores().First(m => m.Principal);
        Assert.True(GetCursorPos(out var original));
        using var injetor = new InjetorEntrada(principal);
        try
        {
            Assert.True(injetor.Aplicar(EventoEntrada.Mover(16384, 32768))); // 1/4 da largura, metade da altura
            Thread.Sleep(50);
            Assert.True(GetCursorPos(out var agora));

            Assert.InRange(agora.X, principal.X + principal.Largura / 4 - 2, principal.X + principal.Largura / 4 + 2);
            Assert.InRange(agora.Y, principal.Y + principal.Altura / 2 - 2, principal.Y + principal.Altura / 2 + 2);
        }
        finally
        {
            SetCursorPos(original.X, original.Y);
        }
    }

    // ---------- Limite ----------

    private sealed class RelogioManual : TimeProvider
    {
        public long Agora;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Agora;
        public void Avancar(TimeSpan t) => Agora += t.Ticks;
    }

    [Fact]
    public void Limite_permite_a_taxa_configurada_e_se_recupera_com_o_tempo()
    {
        var relogio = new RelogioManual();
        var limite = new LimiteEventos(relogio, porSegundo: 10);

        Assert.Equal(10, Enumerable.Range(0, 50).Count(_ => limite.Permitir()));
        relogio.Avancar(TimeSpan.FromMilliseconds(500));
        Assert.Equal(5, Enumerable.Range(0, 50).Count(_ => limite.Permitir()));
        relogio.Avancar(TimeSpan.FromHours(1));
        Assert.Equal(10, Enumerable.Range(0, 50).Count(_ => limite.Permitir())); // não acumula além do máximo
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Ponto
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out Ponto ponto);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetCursorPos(int x, int y);
}
