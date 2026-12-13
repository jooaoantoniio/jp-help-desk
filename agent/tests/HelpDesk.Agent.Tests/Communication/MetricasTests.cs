using HelpDesk.Agent.Communication;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Sistema;
using Microsoft.Extensions.Logging;

namespace HelpDesk.Agent.Tests.Communication;

/// <summary>Monitoramento contínuo (Fase 5c): cálculo, amostragem, falhas e a fila de envio.</summary>
public class MetricasTests
{
    private readonly MedidorDeTeste _medidor = new();
    private readonly FilaMetricas _fila = new();
    private readonly LoggerDeTeste<AmostradorMetricas> _logger = new();
    private readonly AmostradorMetricas _amostrador;

    public MetricasTests() => _amostrador = new AmostradorMetricas(_medidor, _fila, TimeProvider.System, _logger);

    [Fact]
    public void Cpu_e_a_parte_ocupada_do_tempo_entre_duas_leituras()
    {
        // Kernel inclui o ocioso: total = 1000 + 1000 = 2000; ocupado = 2000 - 750 = 1250.
        var cpu = AmostradorMetricas.CalcularCpu(new TemposCpu(0, 0, 0), new TemposCpu(750, 1000, 1000));

        Assert.Equal(62.5, cpu);
    }

    [Theory]
    [InlineData(0, 0, 0)]       // nenhum tempo passou
    [InlineData(-10, 100, 100)] // contador voltou para trás
    public void Leitura_sem_intervalo_ou_incoerente_vira_zero(long ocioso, long kernel, long usuario)
    {
        Assert.Equal(0, AmostradorMetricas.CalcularCpu(new TemposCpu(0, 0, 0), new TemposCpu(ocioso, kernel, usuario)));
    }

    [Fact]
    public void Cpu_fica_entre_0_e_100_com_uma_casa()
    {
        Assert.Equal(100, AmostradorMetricas.CalcularCpu(new TemposCpu(0, 0, 0), new TemposCpu(0, 500, 500)));
        Assert.Equal(33.3, AmostradorMetricas.CalcularCpu(new TemposCpu(0, 0, 0), new TemposCpu(200, 300, 0)));
    }

    [Fact]
    public void Memoria_e_o_percentual_em_uso()
    {
        Assert.Equal(75, AmostradorMetricas.CalcularMemoria(new MemoriaSistema(16_000, 4_000)));
        Assert.Equal(0, AmostradorMetricas.CalcularMemoria(new MemoriaSistema(0, 0)));
    }

    [Fact]
    public void Primeira_leitura_so_guarda_a_referencia_e_a_segunda_vira_amostra()
    {
        _medidor.Cpu = new TemposCpu(100, 200, 200);
        var referencia = _amostrador.Amostrar(null);
        Assert.Empty(_fila.RetirarLote(10));

        _medidor.Cpu = new TemposCpu(150, 300, 300); // +50 ocioso de +200 total
        _medidor.Memoria = new MemoriaSistema(8_000, 2_000);
        _medidor.Volumes = [new VolumeMetricaAgente("C:", 1000, 100)];
        _amostrador.Amostrar(referencia);

        var amostra = Assert.Single(_fila.RetirarLote(10));
        Assert.Equal(75, amostra.CpuPercentual);
        Assert.Equal(75, amostra.MemoriaPercentual);
        Assert.Equal("C:", Assert.Single(amostra.Volumes).Unidade);
        Assert.True(DateTimeOffset.UtcNow - amostra.ColetadaEm < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Falha_repetida_vira_um_aviso_so_e_a_volta_fica_registrada()
    {
        var referencia = _amostrador.Amostrar(null);
        _medidor.FalharMemoria = true;

        referencia = _amostrador.Amostrar(referencia);
        referencia = _amostrador.Amostrar(referencia);
        _medidor.FalharMemoria = false;
        _amostrador.Amostrar(referencia);

        Assert.Single(_fila.RetirarLote(10));
        Assert.Single(_logger.Mensagens, m => m.Nivel == LogLevel.Warning);
        Assert.Contains(_logger.Mensagens, m => m.Nivel == LogLevel.Information && m.Texto.Contains("voltaram"));
    }

    [Fact]
    public void Sem_a_leitura_anterior_da_cpu_a_amostra_e_pulada()
    {
        var referencia = _amostrador.Amostrar(null);
        _medidor.FalharCpu = true;
        referencia = _amostrador.Amostrar(referencia);
        Assert.Null(referencia);

        _medidor.FalharCpu = false;
        referencia = _amostrador.Amostrar(referencia); // volta a ter referência, mas ainda sem média
        _amostrador.Amostrar(referencia);

        Assert.Single(_fila.RetirarLote(10));
    }

    [Fact]
    public void Fila_guarda_a_ultima_hora_e_descarta_as_mais_antigas()
    {
        var inicio = DateTimeOffset.UtcNow;
        for (var i = 0; i < LimitesMetricas.CapacidadeFila + 5; i++)
        {
            _fila.Enfileirar(new AmostraMetricasAgente(inicio.AddMinutes(i), 1, 1, []));
        }

        var lote = _fila.RetirarLote(1000);

        Assert.Equal(LimitesMetricas.CapacidadeFila, lote.Count);
        Assert.Equal(inicio.AddMinutes(5), lote[0].ColetadaEm);
    }

    [Fact]
    public async Task Laco_mede_a_cada_tique_e_para_quando_o_servico_para()
    {
        var relogio = new RelogioManual();
        var amostrador = new AmostradorMetricas(_medidor, _fila, relogio, _logger);
        using var parar = new CancellationTokenSource();
        var execucao = amostrador.ExecutarAsync(parar.Token);

        var recebidas = 0;
        for (var tique = 1; tique <= 2; tique++)
        {
            _medidor.Cpu = _medidor.Cpu with { Kernel = _medidor.Cpu.Kernel + 100, Usuario = _medidor.Cpu.Usuario + 100 };
            relogio.DispararTimers();
            await Esperar.AteAsync(() => (recebidas += _fila.RetirarLote(10).Count) >= tique, TimeSpan.FromSeconds(5));
        }

        await parar.CancelAsync();
        await execucao.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(2, recebidas);
    }

    private sealed class MedidorDeTeste : IMedidorRecursos
    {
        public TemposCpu Cpu { get; set; } = new(0, 0, 0);
        public MemoriaSistema Memoria { get; set; } = new(1000, 500);
        public IReadOnlyList<VolumeMetricaAgente> Volumes { get; set; } = [];
        public bool FalharCpu { get; set; }
        public bool FalharMemoria { get; set; }

        public TemposCpu LerTemposCpu() => FalharCpu ? throw new InvalidOperationException("GetSystemTimes falhou") : Cpu;

        public MemoriaSistema LerMemoria() => FalharMemoria ? throw new InvalidOperationException("GlobalMemoryStatusEx falhou") : Memoria;

        public IReadOnlyList<VolumeMetricaAgente> LerVolumes() => Volumes;
    }
}
