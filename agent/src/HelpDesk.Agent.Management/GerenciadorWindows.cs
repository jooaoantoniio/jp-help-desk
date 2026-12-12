using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Sistema;

namespace HelpDesk.Agent.Management;

/// <summary>Implementação Windows de <see cref="IGerenciadorSistema"/> (processos pelo WTS, serviços pelo SCM).</summary>
/// <param name="servicoAgente">Nome do serviço do agente (não pode ser parado nem reiniciado pelo painel).</param>
public sealed class GerenciadorWindows(string servicoAgente) : IGerenciadorSistema
{
    private readonly ProcessosWindows _processos = new();
    private readonly ServicosWindows _servicos = new(servicoAgente);
    private readonly Lock _trava = new();

    public IReadOnlyList<ProcessoAgente> ListarProcessos(CancellationToken ct)
    {
        // O cache de contas (SID → nome) não é thread-safe: uma lista por vez.
        lock (_trava)
        {
            return _processos.Listar(ct);
        }
    }

    public IReadOnlyList<ServicoAgente> ListarServicos() => _servicos.Listar();

    public ResultadoGerenciamento EncerrarProcesso(int pid, string nome, DateTimeOffset? iniciadoEm) =>
        _processos.Encerrar(pid, nome, iniciadoEm);

    public ResultadoGerenciamento AlterarServico(string nome, string acao) => _servicos.Alterar(nome, acao);
}
