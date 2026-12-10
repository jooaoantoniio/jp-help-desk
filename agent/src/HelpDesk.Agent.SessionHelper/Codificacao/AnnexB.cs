namespace HelpDesk.Agent.SessionHelper.Codificacao;

/// <summary>
/// H.264 no formato Annex B: unidades NAL separadas por 00 00 01 ou 00 00 00 01. É o que o codificador do Windows
/// entrega e o que o empacotador RTP do SIPSorcery espera.
/// </summary>
public static class AnnexB
{
    public const int NalIdr = 5;
    public const int NalSps = 7;
    public const int NalPps = 8;

    /// <summary>Tipos das unidades NAL (5 bits baixos do primeiro byte de cada uma), na ordem.</summary>
    public static List<int> TiposNal(ReadOnlySpan<byte> dados)
    {
        var tipos = new List<int>();
        var i = 0;
        while (ProximoInicio(dados, i) is var (inicio, tamanhoPrefixo) && inicio >= 0)
        {
            var nal = inicio + tamanhoPrefixo;
            if (nal < dados.Length)
            {
                tipos.Add(dados[nal] & 0x1F);
            }
            i = nal;
        }
        return tipos;
    }

    /// <summary>Quadro decodificável sozinho: tem IDR.</summary>
    public static bool EhQuadroChave(ReadOnlySpan<byte> dados) => TiposNal(dados).Contains(NalIdr);

    /// <summary>
    /// Garante SPS/PPS antes do IDR: quem entra no meio da transmissão (ou o navegador após perda de pacotes) só
    /// decodifica a partir de um IDR que traga os parâmetros junto.
    /// </summary>
    public static byte[] ComParametros(byte[] quadro, ReadOnlySpan<byte> cabecalhoSequencia)
    {
        var tipos = TiposNal(quadro);
        if (!tipos.Contains(NalIdr) || tipos.Contains(NalSps) || cabecalhoSequencia.IsEmpty)
        {
            return quadro;
        }
        return [.. cabecalhoSequencia, .. quadro];
    }

    private static (int Inicio, int Tamanho) ProximoInicio(ReadOnlySpan<byte> dados, int desde)
    {
        for (var i = desde; i + 2 < dados.Length; i++)
        {
            if (dados[i] == 0 && dados[i + 1] == 0)
            {
                if (dados[i + 2] == 1)
                {
                    return (i, 3);
                }
                if (i + 3 < dados.Length && dados[i + 2] == 0 && dados[i + 3] == 1)
                {
                    return (i, 4);
                }
            }
        }
        return (-1, 0);
    }
}
