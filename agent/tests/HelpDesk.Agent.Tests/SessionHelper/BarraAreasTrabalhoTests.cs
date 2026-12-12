using HelpDesk.Agent.SessionHelper.Barra;

namespace HelpDesk.Agent.Tests.SessionHelper;

/// <summary>Barra em cada área de trabalho que aparece na tela (tela de login, UAC): ADR-018, 4b. Barras falsas.</summary>
public class BarraAreasTrabalhoTests
{
    private sealed class BarraFalsa(string area, Action aoEncerrar, Action? aoRetirar) : IBarraSessao
    {
        public string Area { get; } = area;
        public bool SemControle;
        public bool Fechada;
        public bool TemSoVer => aoRetirar is not null;
        public void ClicarEncerrar() => aoEncerrar();
        public void ClicarSoVer() => aoRetirar!();
        public void MostrarSemControle() => SemControle = true;
        public void Dispose() => Fechada = true;
    }

    private sealed class Cenario
    {
        public string? Entrada = "Default";
        public List<BarraFalsa> Barras { get; } = [];
        public HashSet<string> Recusar { get; } = [];
        public int Encerradas;
        public int Retiradas;
        public BarraAreasTrabalho Barra { get; }

        public Cenario(bool controle = true)
        {
            Barra = new BarraAreasTrabalho(new OpcoesBarra("Ana Técnica"), () => Encerradas++, controle ? () => Retiradas++ : null,
                Fonte, "Default", Criar, tempo: null);
        }

        private nint Fonte(out string? nome)
        {
            nome = Entrada;
            return Entrada is null ? 0 : 1 + Entrada.Length;
        }

        private IBarraSessao Criar(OpcoesBarra opcoes, Action aoEncerrar, Action? aoRetirar, nint area)
        {
            var nome = area == 0 ? "Default" : Entrada!;
            if (Recusar.Contains(nome))
            {
                throw new BarraIndisponivelException("sem janela");
            }
            var barra = new BarraFalsa(nome, aoEncerrar, aoRetirar);
            Barras.Add(barra);
            return barra;
        }
    }

    [Fact]
    public void Comeca_so_com_a_barra_da_area_do_usuario()
    {
        var c = new Cenario();

        Assert.Equal(["Default"], c.Barra.Areas);
        Assert.Single(c.Barras);
    }

    [Fact]
    public void Tela_segura_na_frente_ganha_a_sua_barra_uma_vez_e_ela_fica_ate_o_fim()
    {
        var c = new Cenario();

        c.Entrada = "Winlogon";
        c.Barra.Acompanhar();
        c.Barra.Acompanhar();
        c.Entrada = "Default";
        c.Barra.Acompanhar();

        Assert.Equal(["Default", "Winlogon"], c.Barra.Areas.Order());
        Assert.Equal(2, c.Barras.Count);

        c.Barra.Dispose();
        Assert.All(c.Barras, b => Assert.True(b.Fechada));
        c.Entrada = "Outra";
        c.Barra.Acompanhar(); // depois do fim, nada novo
        Assert.Equal(2, c.Barras.Count);
    }

    [Fact]
    public void Sem_permissao_para_abrir_a_tela_segura_nada_muda()
    {
        var c = new Cenario { Entrada = null };

        c.Barra.Acompanhar();

        Assert.Single(c.Barras);
    }

    [Fact]
    public void Encerrar_vale_uma_vez_em_qualquer_barra()
    {
        var c = new Cenario { Entrada = "Winlogon" };
        c.Barra.Acompanhar();

        c.Barras[1].ClicarEncerrar();
        c.Barras[0].ClicarEncerrar();

        Assert.Equal(1, c.Encerradas);
    }

    [Fact]
    public void So_ver_em_uma_barra_avisa_uma_vez_e_muda_todas_inclusive_as_que_aparecerem_depois()
    {
        var c = new Cenario { Entrada = "Winlogon" };
        c.Barra.Acompanhar();

        c.Barras[1].ClicarSoVer();
        c.Barras[0].ClicarSoVer();
        c.Entrada = "Outra";
        c.Barra.Acompanhar();

        Assert.Equal(1, c.Retiradas);
        Assert.All(c.Barras, b => Assert.True(b.SemControle));
    }

    [Fact]
    public void Sem_controle_nenhuma_barra_tem_so_ver()
    {
        var c = new Cenario(controle: false) { Entrada = "Winlogon" };
        c.Barra.Acompanhar();

        Assert.Equal(2, c.Barras.Count);
        Assert.All(c.Barras, b => Assert.False(b.TemSoVer));
    }

    [Fact]
    public void Falha_ao_criar_na_tela_segura_mantem_a_principal_e_nao_tenta_de_novo()
    {
        var c = new Cenario();
        c.Recusar.Add("Winlogon");
        c.Entrada = "Winlogon";

        c.Barra.Acompanhar();
        c.Barra.Acompanhar();

        Assert.Equal(["Default"], c.Barra.Areas);
    }

    [Fact]
    public void Falha_na_barra_principal_impede_a_sessao()
    {
        Assert.Throws<BarraIndisponivelException>(() => new BarraAreasTrabalho(new OpcoesBarra("Ana"), () => { }, null,
            (out string? nome) => { nome = "Default"; return 1; }, "Default",
            (_, _, _, _) => throw new BarraIndisponivelException("sem área de trabalho"), tempo: null));
    }
}
