using JpHelpDesk.Api.DTOs.Agentes;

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
    private readonly Dictionary<Guid, Dictionary<string, (Action Abortar, long Ordem)>> _conexoes = [];
    private readonly Dictionary<Guid, IReadOnlyList<SessaoWindowsAgente>> _sessoes = [];
    private long _ordem;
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

            doDispositivo[conexaoId] = (abortar, ++_ordem);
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
                _sessoes.Remove(dispositivoId);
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

    /// <summary>
    /// Conexão mais recente do dispositivo (a que recebe comandos do terminal). Durante uma reconexão pode haver
    /// duas por instantes; a antiga está caindo.
    /// </summary>
    public string? UltimaConexao(Guid dispositivoId)
    {
        lock (_trava)
        {
            return _conexoes.TryGetValue(dispositivoId, out var doDispositivo) && doDispositivo.Count > 0
                ? doDispositivo.MaxBy(c => c.Value.Ordem).Key
                : null;
        }
    }

    /// <summary>A conexão continua aberta?</summary>
    public bool EstaConectada(Guid dispositivoId, string conexaoId)
    {
        lock (_trava)
        {
            return _conexoes.TryGetValue(dispositivoId, out var doDispositivo) && doDispositivo.ContainsKey(conexaoId);
        }
    }

    /// <summary>
    /// Guarda as sessões do Windows informadas pela conexão (Parte 4c). Só vale enquanto o dispositivo está
    /// conectado: o dado é do momento, por isso fica em memória e não no banco.
    /// </summary>
    public void InformarSessoes(Guid dispositivoId, string conexaoId, IReadOnlyList<SessaoWindowsAgente> sessoes)
    {
        lock (_trava)
        {
            if (_conexoes.TryGetValue(dispositivoId, out var doDispositivo) && doDispositivo.ContainsKey(conexaoId))
            {
                _sessoes[dispositivoId] = [.. sessoes];
            }
        }
    }

    /// <summary>Sessões do Windows do dispositivo conectado (vazio se offline ou se o agente não informa).</summary>
    public IReadOnlyList<SessaoWindowsAgente> SessoesDe(Guid dispositivoId)
    {
        lock (_trava)
        {
            return _sessoes.TryGetValue(dispositivoId, out var sessoes) ? sessoes : [];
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
            _sessoes.Remove(dispositivoId);
            if (!_conexoes.Remove(dispositivoId, out var doDispositivo))
            {
                return 0;
            }

            abortar = [.. doDispositivo.Values.Select(c => c.Abortar)];
        }

        // Fora da trava: abortar dispara OnDisconnectedAsync, que chama Desconectar (e pegaria a trava).
        foreach (var acao in abortar)
        {
            acao();
        }

        return abortar.Length;
    }
}
