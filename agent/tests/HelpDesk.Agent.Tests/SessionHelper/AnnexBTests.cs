using HelpDesk.Agent.SessionHelper.Codificacao;

namespace HelpDesk.Agent.Tests.SessionHelper;

public class AnnexBTests
{
    private static readonly byte[] Sps = [0, 0, 0, 1, 0x67, 0x42, 0xC0, 0x1E];
    private static readonly byte[] Pps = [0, 0, 0, 1, 0x68, 0xCE, 0x3C, 0x80];
    private static readonly byte[] Idr = [0, 0, 1, 0x65, 0x88, 0x84, 0x00];
    private static readonly byte[] Comum = [0, 0, 0, 1, 0x41, 0x9A, 0x00];

    [Fact]
    public void Lista_os_tipos_com_prefixos_de_3_e_4_bytes()
    {
        Assert.Equal([7, 8, 5], AnnexB.TiposNal([.. Sps, .. Pps, .. Idr]));
        Assert.Equal([1], AnnexB.TiposNal(Comum));
        Assert.Empty(AnnexB.TiposNal([1, 2, 3]));
    }

    [Fact]
    public void Quadro_chave_e_o_que_tem_IDR()
    {
        Assert.True(AnnexB.EhQuadroChave([.. Sps, .. Pps, .. Idr]));
        Assert.False(AnnexB.EhQuadroChave(Comum));
    }

    [Fact]
    public void Poe_SPS_e_PPS_antes_do_IDR_quando_faltam()
    {
        var resultado = AnnexB.ComParametros(Idr, [.. Sps, .. Pps]);

        Assert.Equal([7, 8, 5], AnnexB.TiposNal(resultado));
    }

    [Fact]
    public void Nao_duplica_parametros_nem_mexe_em_quadro_comum()
    {
        byte[] completo = [.. Sps, .. Pps, .. Idr];

        Assert.Same(completo, AnnexB.ComParametros(completo, [.. Sps, .. Pps]));
        Assert.Same(Comum, AnnexB.ComParametros(Comum, [.. Sps, .. Pps]));
        Assert.Same(Idr, AnnexB.ComParametros(Idr, []));
    }
}
