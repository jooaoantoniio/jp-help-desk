using HelpDesk.Agent.Core.Contratos;

namespace HelpDesk.Agent.Core.Sistema;

/// <summary>
/// Tempos acumulados de CPU do sistema (unidades de 100 ns), somando todos os núcleos.
/// <paramref name="Kernel"/> já inclui o tempo ocioso, como no GetSystemTimes do Windows.
/// </summary>
public readonly record struct TemposCpu(long Ocioso, long Kernel, long Usuario);

public readonly record struct MemoriaSistema(long TotalBytes, long DisponivelBytes);

/// <summary>Leituras do monitoramento contínuo. Só leitura, sem efeito na máquina.</summary>
public interface IMedidorRecursos
{
    TemposCpu LerTemposCpu();

    MemoriaSistema LerMemoria();

    /// <summary>Volumes fixos prontos (discos locais; nada de rede, USB removível ou leitor de CD).</summary>
    IReadOnlyList<VolumeMetricaAgente> LerVolumes();
}
