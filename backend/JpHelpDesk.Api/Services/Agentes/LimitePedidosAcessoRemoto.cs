using JpHelpDesk.Api.Models;

namespace JpHelpDesk.Api.Services.Agentes;

/// <summary>Pedido barrado pelo limite: a mensagem para o técnico e quanto falta para poder pedir de novo.</summary>
public record BloqueioPedido(string Mensagem, TimeSpan Espera);

/// <summary>
/// Limite de pedidos de acesso remoto (ADR-021), em janelas deslizantes contadas a partir do histórico de sessões:
/// <list type="bullet">
/// <item>por técnico, somando todos os computadores, no último minuto (freio contra automação);</item>
/// <item>do mesmo técnico ao mesmo computador, numa janela maior (o usuário não é incomodado por janelas de aceite
/// repetidas).</item>
/// </list>
/// </summary>
public static class LimitePedidosAcessoRemoto
{
    public static readonly TimeSpan JanelaTecnico = TimeSpan.FromMinutes(1);

    /// <summary>Desde quando o histórico precisa ser lido para avaliar as duas regras.</summary>
    public static DateTimeOffset LerDesde(DateTimeOffset agora, AcessoRemotoOptions.LimitePedidosOptions limites) =>
        agora - Maior(JanelaTecnico, JanelaComputador(limites));

    /// <summary>null = pode pedir. Havendo as duas regras estouradas, vale a espera mais longa.</summary>
    public static BloqueioPedido? Verificar(
        IEnumerable<PedidoAcessoRemoto> pedidosDoTecnico,
        Guid dispositivoId,
        DateTimeOffset agora,
        AcessoRemotoOptions.LimitePedidosOptions limites)
    {
        var pedidos = pedidosDoTecnico.Select(p => p.SolicitadaEm).Order().ToList();
        var noComputador = pedidosDoTecnico.Where(p => p.DispositivoId == dispositivoId).Select(p => p.SolicitadaEm).Order().ToList();

        var esperaTecnico = Espera(pedidos, agora, JanelaTecnico, limites.PorTecnicoPorMinuto);
        var janelaComputador = JanelaComputador(limites);
        var esperaComputador = Espera(noComputador, agora, janelaComputador, limites.PorComputador);

        if (esperaComputador is { } ec && (esperaTecnico is not { } et || ec >= et))
        {
            return new BloqueioPedido(
                $"Você já pediu acesso a este computador {limites.PorComputador} {(limites.PorComputador == 1 ? "vez" : "vezes")} nos últimos " +
                $"{limites.JanelaComputadorMinutos} minutos. Para não incomodar o usuário, tente de novo em {Formatar(ec)}.",
                ec);
        }

        if (esperaTecnico is { } espera)
        {
            return new BloqueioPedido(
                $"Muitos pedidos de acesso remoto no último minuto ({limites.PorTecnicoPorMinuto} no máximo). " +
                $"Tente de novo em {Formatar(espera)}.",
                espera);
        }

        return null;
    }

    /// <summary>"25 s" até um minuto; acima disso, minutos arredondados para cima ("7 min").</summary>
    public static string Formatar(TimeSpan espera) =>
        espera <= TimeSpan.FromMinutes(1)
            ? $"{Math.Max(1, (int)Math.Ceiling(espera.TotalSeconds))} s"
            : $"{(int)Math.Ceiling(espera.TotalMinutes)} min";

    /// <summary>
    /// Com <c>c</c> pedidos dentro da janela e limite <c>L</c>, o próximo só cabe quando <c>c - L + 1</c> deles saírem
    /// da janela: espera até o pedido de índice <c>c - L</c> (do mais antigo) completar a janela.
    /// </summary>
    private static TimeSpan? Espera(List<DateTimeOffset> ordenados, DateTimeOffset agora, TimeSpan janela, int limite)
    {
        if (limite < 1)
        {
            return null;
        }

        var naJanela = ordenados.Where(s => s > agora - janela).ToList();
        if (naJanela.Count < limite)
        {
            return null;
        }

        return naJanela[naJanela.Count - limite] + janela - agora;
    }

    private static TimeSpan JanelaComputador(AcessoRemotoOptions.LimitePedidosOptions limites) =>
        TimeSpan.FromMinutes(Math.Max(0, limites.JanelaComputadorMinutos));

    private static TimeSpan Maior(TimeSpan a, TimeSpan b) => a >= b ? a : b;
}
