namespace JpHelpDesk.Api.Services.Agentes;

/// <summary>
/// Quais dispositivos estão conectados ao hub agora (fonte do status online/offline) e como derrubar
/// essas conexões. Um dispositivo pode ter mais de uma conexão por instantes (reconexão antes de a
/// anterior cair).
/// </summary>
/// <remarks>
/// Singleton em memória: correto para uma instância da API. Para escalar horizontalmente,
/// trocar por backplane (Redis/Azure SignalR) — registrado em docs/remote-management/decisoes.md.
/// </remarks>
public class ConexoesAgentes
{
    private readonly Dictionary<Guid, Dictionary<string, Action>> _conexoes = [];
    private readonly Lock _trava = new();

    /// <param name="dispositivoId">Dispositivo autenticado.</param>
    /// <param name="conexaoId">ID da conexão no SignalR.</param>
    /// <param name="abortar">Encerra a conexão (usado quando o dispositivo é revogado).</param>
    public void Conectar(Guid dispositivoId, string conexaoId, Action abortar)
    {
        lock (_trava)
        {
            if (!_conexoes.TryGetValue(dispositivoId, out var doDispositivo))
            {
                _conexoes[dispositivoId] = doDispositivo = [];
            }

            doDispositivo[conexaoId] = abortar;
        }
    }

    public void Desconectar(Guid dispositivoId, string conexaoId)
    {
        lock (_trava)
        {
            if (_conexoes.TryGetValue(dispositivoId, out var doDispositivo)
                && doDispositivo.Remove(conexaoId)
                && doDispositivo.Count == 0)
            {
                _conexoes.Remove(dispositivoId);
            }
        }
    }

    public bool EstaOnline(Guid dispositivoId)
    {
        lock (_trava)
        {
            return _conexoes.ContainsKey(dispositivoId);
        }
    }

    /// <summary>IDs das conexões abertas do dispositivo (para mandar mensagens pelo hub).</summary>
    public IReadOnlyList<string> ConexoesDe(Guid dispositivoId)
    {
        lock (_trava)
        {
            return _conexoes.TryGetValue(dispositivoId, out var doDispositivo) ? [.. doDispositivo.Keys] : [];
        }
    }

    public IReadOnlyCollection<Guid> Online()
    {
        lock (_trava)
        {
            return [.. _conexoes.Keys];
        }
    }

    /// <summary>Encerra todas as conexões do dispositivo. Devolve quantas foram encerradas.</summary>
    public int Derrubar(Guid dispositivoId)
    {
        Action[] abortar;
        lock (_trava)
        {
            if (!_conexoes.Remove(dispositivoId, out var doDispositivo))
            {
                return 0;
            }

            abortar = [.. doDispositivo.Values];
        }

        // Fora da trava: abortar dispara OnDisconnectedAsync, que chama Desconectar (e pegaria a trava).
        foreach (var acao in abortar)
        {
            acao();
        }

        return abortar.Length;
    }
}
