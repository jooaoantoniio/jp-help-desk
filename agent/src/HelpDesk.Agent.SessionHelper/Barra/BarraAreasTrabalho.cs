using HelpDesk.Agent.SessionHelper.Captura;

namespace HelpDesk.Agent.SessionHelper.Barra;

/// <summary>
/// A barra em toda área de trabalho que aparecer na tela durante a sessão (ADR-018, 4b): a do usuário e, como SYSTEM,
/// também a segura (tela de bloqueio, login, Ctrl+Alt+Del e UAC). Quem estiver na frente do computador vê o aviso e
/// pode clicar "Encerrar" mesmo na tela de login — o acesso nunca fica oculto.
/// </summary>
/// <remarks>
/// A primeira barra é a da área de trabalho do processo (falhar nela impede a sessão, como antes). As outras são
/// criadas quando a área de trabalho de entrada muda (conferido a cada <see cref="Intervalo"/>) e ficam até o fim:
/// cada uma vive na sua área de trabalho e só aparece quando ela está na tela. "Encerrar" e "Só ver" valem uma vez,
/// em qualquer barra; "Só ver" atualiza todas.
/// </remarks>
public sealed class BarraAreasTrabalho : IBarraSessao
{
    public static readonly TimeSpan Intervalo = TimeSpan.FromMilliseconds(500);

    /// <summary>Área de trabalho na tela agora: handle (0 se não puder abrir) e nome.</summary>
    public delegate nint FonteAreaTrabalho(out string? nome);

    private readonly OpcoesBarra _opcoes;
    private readonly Action _aoEncerrar;
    private readonly Action? _aoRetirarControle;
    private readonly FonteAreaTrabalho _entrada;
    private readonly Func<OpcoesBarra, Action, Action?, nint, IBarraSessao> _criar;
    private readonly Lock _trava = new();
    private readonly Dictionary<string, IBarraSessao> _barras = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _falharam = new(StringComparer.OrdinalIgnoreCase);
    private readonly ITimer? _timer;
    private int _encerrada;
    private int _controleRetirado;
    private bool _fechada;

    /// <summary>Barra real do Windows, acompanhando a área de trabalho de entrada.</summary>
    public BarraAreasTrabalho(OpcoesBarra opcoes, Action aoEncerrar, Action? aoRetirarControle, TimeProvider tempo)
        : this(opcoes, aoEncerrar, aoRetirarControle, AreaTrabalhoEntrada.Abrir, AreaTrabalhoEntrada.NomeDaThread() ?? "Default",
            (o, e, r, area) => new BarraSessao(o, e, r, area), tempo)
    {
    }

    /// <param name="areaProcesso">Nome da área de trabalho onde a primeira barra é criada (a do processo).</param>
    /// <param name="tempo"><c>null</c>: sem acompanhamento automático (testes chamam <see cref="Acompanhar"/>).</param>
    /// <exception cref="BarraIndisponivelException">A barra principal não pôde ser criada.</exception>
    internal BarraAreasTrabalho(OpcoesBarra opcoes, Action aoEncerrar, Action? aoRetirarControle, FonteAreaTrabalho entrada,
        string areaProcesso, Func<OpcoesBarra, Action, Action?, nint, IBarraSessao> criar, TimeProvider? tempo)
    {
        _opcoes = opcoes;
        _aoEncerrar = aoEncerrar;
        _aoRetirarControle = aoRetirarControle;
        _entrada = entrada;
        _criar = criar;

        _barras[areaProcesso] = criar(opcoes, Encerrar, aoRetirarControle is null ? null : RetirarControle, 0);
        Acompanhar();
        _timer = tempo?.CreateTimer(_ => Acompanhar(), null, Intervalo, Intervalo);
    }

    /// <summary>Áreas de trabalho com barra (para testes e diagnóstico).</summary>
    public IReadOnlyCollection<string> Areas
    {
        get
        {
            lock (_trava)
            {
                return [.. _barras.Keys];
            }
        }
    }

    /// <summary>Cria a barra na área de trabalho que está na tela, se ainda não houver uma lá.</summary>
    internal void Acompanhar()
    {
        var area = _entrada(out var nome);
        if (area == 0 || nome is null)
        {
            return; // sem permissão para abrir (helper comum na tela segura): nada a fazer
        }

        lock (_trava)
        {
            if (_fechada || _barras.ContainsKey(nome) || _falharam.Contains(nome))
            {
                return;
            }

            try
            {
                var barra = _criar(_opcoes, Encerrar, _aoRetirarControle is null ? null : RetirarControle, area);
                if (Volatile.Read(ref _controleRetirado) == 1)
                {
                    barra.MostrarSemControle();
                }
                _barras[nome] = barra;
            }
            catch (BarraIndisponivelException)
            {
                // A barra principal continua; não tenta de novo a cada meio segundo.
                _falharam.Add(nome);
            }
        }
    }

    private void Encerrar()
    {
        if (Interlocked.Exchange(ref _encerrada, 1) == 0)
        {
            _aoEncerrar();
        }
    }

    private void RetirarControle()
    {
        if (Interlocked.Exchange(ref _controleRetirado, 1) != 0)
        {
            return;
        }

        lock (_trava)
        {
            foreach (var barra in _barras.Values)
            {
                barra.MostrarSemControle(); // a que foi clicada já mudou; nas outras, muda agora
            }
        }
        _aoRetirarControle!();
    }

    public void Dispose()
    {
        _timer?.Dispose();
        List<IBarraSessao> barras;
        lock (_trava)
        {
            _fechada = true;
            barras = [.. _barras.Values];
            _barras.Clear();
        }

        foreach (var barra in barras)
        {
            barra.Dispose();
        }
    }
}
