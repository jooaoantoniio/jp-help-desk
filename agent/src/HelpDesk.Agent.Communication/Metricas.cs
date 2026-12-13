using System.Threading.Channels;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Sistema;
using Microsoft.Extensions.Logging;

namespace HelpDesk.Agent.Communication;

/// <summary>
/// Amostras à espera de envio. Limitada a 1 hora (<see cref="LimitesMetricas.CapacidadeFila"/>): offline por mais
/// tempo, as mais antigas são descartadas e o gráfico mostra um buraco nesse trecho.
/// </summary>
public sealed class FilaMetricas(int capacidade = LimitesMetricas.CapacidadeFila)
{
    private readonly Channel<AmostraMetricasAgente> _canal = Channel.CreateBounded<AmostraMetricasAgente>(
        new BoundedChannelOptions(capacidade) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    public void Enfileirar(AmostraMetricasAgente amostra) => _canal.Writer.TryWrite(amostra);

    public List<AmostraMetricasAgente> RetirarLote(int maximo)
    {
        var lote = new List<AmostraMetricasAgente>(maximo);
        while (lote.Count < maximo && _canal.Reader.TryRead(out var amostra))
        {
            lote.Add(amostra);
        }

        return lote;
    }
}

/// <summary>
/// Monitoramento contínuo (Fase 5c, ADR-020): a cada minuto mede CPU, memória e discos e põe a amostra na
/// <see cref="FilaMetricas"/>. Roda independente da conexão; o <see cref="AgenteRuntime"/> envia a fila quando
/// está conectado. A CPU é a média do minuto inteiro (diferença entre duas leituras de GetSystemTimes), e não um
/// instante, para um pico de 1 s não parecer um minuto de CPU cheia.
/// </summary>
public sealed class AmostradorMetricas(
    IMedidorRecursos medidor, FilaMetricas fila, TimeProvider tempo, ILogger<AmostradorMetricas> logger)
{
    private bool _falhando;

    public async Task ExecutarAsync(CancellationToken ct)
    {
        var anterior = LerCpu();
        using var relogio = new PeriodicTimer(LimitesMetricas.Intervalo, tempo);
        try
        {
            while (await relogio.WaitForNextTickAsync(ct))
            {
                anterior = Amostrar(anterior);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// Mede e enfileira uma amostra. Devolve a leitura de CPU para a próxima (null se a leitura falhou: a próxima
    /// amostra é pulada, porque sem a leitura anterior não há média).
    /// </summary>
    internal TemposCpu? Amostrar(TemposCpu? anterior)
    {
        var atual = LerCpu();
        if (anterior is null || atual is null)
        {
            return atual;
        }

        try
        {
            var memoria = medidor.LerMemoria();
            fila.Enfileirar(new AmostraMetricasAgente(
                tempo.GetUtcNow(),
                CalcularCpu(anterior.Value, atual.Value),
                CalcularMemoria(memoria),
                medidor.LerVolumes()));
            Recuperou();
        }
        catch (Exception e)
        {
            Falhou(e);
        }

        return atual;
    }

    /// <summary>Percentual de CPU ocupada entre duas leituras (0 a 100, uma casa decimal).</summary>
    public static double CalcularCpu(TemposCpu antes, TemposCpu depois)
    {
        var ocioso = depois.Ocioso - antes.Ocioso;
        var total = depois.Kernel - antes.Kernel + (depois.Usuario - antes.Usuario);
        if (total <= 0 || ocioso < 0)
        {
            return 0;
        }

        return Math.Round(Math.Clamp(100.0 * (total - ocioso) / total, 0, 100), 1);
    }

    /// <summary>Percentual de memória física em uso (0 a 100, uma casa decimal).</summary>
    public static double CalcularMemoria(MemoriaSistema memoria) =>
        memoria.TotalBytes <= 0
            ? 0
            : Math.Round(Math.Clamp(100.0 * (memoria.TotalBytes - memoria.DisponivelBytes) / memoria.TotalBytes, 0, 100), 1);

    private TemposCpu? LerCpu()
    {
        try
        {
            var tempos = medidor.LerTemposCpu();
            return tempos;
        }
        catch (Exception e)
        {
            Falhou(e);
            return null;
        }
    }

    /// <summary>Uma falha que se repete a cada minuto vira um aviso só, e não 60 por hora no log remoto.</summary>
    private void Falhou(Exception e)
    {
        if (!_falhando)
        {
            _falhando = true;
            logger.LogWarning("Monitoramento: não foi possível medir os recursos ({Erro}). Tentando de novo a cada minuto.", e.Message);
        }
    }

    private void Recuperou()
    {
        if (_falhando)
        {
            _falhando = false;
            logger.LogInformation("Monitoramento: medições voltaram ao normal.");
        }
    }
}
