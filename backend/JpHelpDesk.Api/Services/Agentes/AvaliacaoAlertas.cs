using System.Globalization;
using System.Security.Cryptography;
using JpHelpDesk.Api.DTOs.Gerenciamento;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Models.Enums;
using JpHelpDesk.Api.Repositories;
using JpHelpDesk.Api.Services.Security;

namespace JpHelpDesk.Api.Services.Agentes;

/// <summary>Quantos alertas uma rodada abriu e resolveu.</summary>
public record ResultadoAvaliacaoAlertas(int Abertos, int Resolvidos);

/// <summary>
/// Uma rodada de avaliação dos alertas (Fase 5d — ADR-020), chamada a cada minuto por <see cref="AvaliadorAlertas"/>.
/// Abre um alerta e um chamado quando a situação passa da regra e resolve o alerta quando ela normaliza.
/// </summary>
public interface IAvaliacaoAlertas
{
    /// <param name="monitorandoDesde">
    /// Quando a API começou a vigiar. Um computador só conta como offline a partir daqui: depois de a própria API
    /// ficar fora do ar, os agentes precisam de alguns segundos para reconectar e não devem virar uma enxurrada de
    /// alertas.
    /// </param>
    /// <param name="cancellationToken">Token de cancelamento.</param>
    Task<ResultadoAvaliacaoAlertas> AvaliarAsync(DateTimeOffset monitorandoDesde, CancellationToken cancellationToken);
}

/// <summary>Lê agora a lista de serviços de computadores online (pedido da 5a).</summary>
public interface ILeitorServicos
{
    /// <summary>Lista por dispositivo; dispositivo ausente = não deu para ler nesta rodada (nada muda).</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<ServicoDispositivo>>> LerAsync(
        IReadOnlyCollection<Guid> dispositivos, CancellationToken cancellationToken);
}

public class AvaliacaoAlertas(
    IAlertaRepository repositorio,
    ILeitorServicos leitorServicos,
    ConexoesAgentes conexoes,
    IAuditoriaService auditoria,
    ISenhaHasher senhaHasher,
    TimeProvider timeProvider,
    ILogger<AvaliacaoAlertas> logger) : IAvaliacaoAlertas
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private readonly List<(Alerta Alerta, bool Abriu)> _mudancas = [];
    private Usuario? _sistema;
    private Categoria? _categoria;

    public async Task<ResultadoAvaliacaoAlertas> AvaliarAsync(DateTimeOffset monitorandoDesde, CancellationToken cancellationToken)
    {
        _mudancas.Clear();
        var agora = timeProvider.GetUtcNow();
        var regras = (await repositorio.ListarRegrasAsync(cancellationToken)).ToDictionary(r => r.Tipo);
        var dispositivos = (await repositorio.ListarDispositivosAtivosAsync(cancellationToken)).ToDictionary(d => d.Id);
        var abertos = await repositorio.ListarAbertosParaAvaliarAsync(cancellationToken);
        var servicos = await repositorio.ListarServicosParaAvaliarAsync(cancellationToken);

        ResolverSemMotivoParaContinuar(abertos, regras, dispositivos, servicos, agora);
        var ativos = abertos.Where(a => a.ResolvidoEm is null).ToList();

        if (Ativa(regras, TipoAlerta.Offline) is { } offline)
        {
            await AvaliarOfflineAsync(offline, dispositivos.Values, ativos, monitorandoDesde, agora, cancellationToken);
        }

        foreach (var recurso in (TipoAlerta[])[TipoAlerta.Cpu, TipoAlerta.Memoria, TipoAlerta.Disco])
        {
            if (Ativa(regras, recurso) is { } regra)
            {
                await AvaliarRecursoAsync(regra, dispositivos, ativos, agora, cancellationToken);
            }
        }

        if (Ativa(regras, TipoAlerta.Servico) is { } regraServico)
        {
            await AvaliarServicosAsync(regraServico, dispositivos, servicos, ativos, agora, cancellationToken);
        }

        await repositorio.SalvarAlteracoesAsync(cancellationToken);
        await AuditarAsync(dispositivos, cancellationToken);

        return new ResultadoAvaliacaoAlertas(_mudancas.Count(m => m.Abriu), _mudancas.Count(m => !m.Abriu));
    }

    // ---------- Regras ----------

    /// <summary>Alertas cuja razão de existir acabou: dispositivo revogado, regra desligada, serviço não mais vigiado.</summary>
    private void ResolverSemMotivoParaContinuar(
        List<Alerta> abertos,
        Dictionary<TipoAlerta, RegraAlerta> regras,
        Dictionary<Guid, DispositivoAvaliado> dispositivos,
        List<ServicoMonitorado> servicos,
        DateTimeOffset agora)
    {
        foreach (var alerta in abertos)
        {
            var motivo = !dispositivos.ContainsKey(alerta.DispositivoId) ? "O computador foi revogado."
                : Ativa(regras, alerta.Tipo) is null ? "A regra deste tipo de alerta foi desligada."
                : alerta.Tipo == TipoAlerta.Servico
                    && !servicos.Any(s => s.DispositivoId == alerta.DispositivoId && Iguais(s.Nome, alerta.Chave))
                    ? "O serviço deixou de ser monitorado."
                : null;

            if (motivo is not null)
            {
                Resolver(alerta, motivo, agora);
            }
        }
    }

    private async Task AvaliarOfflineAsync(
        RegraAlerta regra,
        IEnumerable<DispositivoAvaliado> dispositivos,
        List<Alerta> ativos,
        DateTimeOffset monitorandoDesde,
        DateTimeOffset agora,
        CancellationToken cancellationToken)
    {
        foreach (var dispositivo in dispositivos)
        {
            var aberto = Aberto(ativos, dispositivo.Id, TipoAlerta.Offline, string.Empty);
            if (conexoes.EstaOnline(dispositivo.Id))
            {
                if (aberto is not null)
                {
                    Resolver(aberto, "O computador voltou a ficar online.", agora);
                }

                continue;
            }

            // O sinal de vida (a cada 30 s) atualiza o último contato; sem nenhum, conta desde o registro.
            var ultimoSinal = dispositivo.UltimoContatoEm ?? dispositivo.RegistradoEm;
            var semContato = agora - Maior(ultimoSinal, monitorandoDesde);
            if (aberto is null && semContato >= TimeSpan.FromMinutes(regra.DuracaoMinutos))
            {

                await AbrirAsync(dispositivo, TipoAlerta.Offline, string.Empty, "offline",
                    $"O computador está sem contato com o servidor há {Tempo(agora - ultimoSinal)} (regra: offline por {Minutos(regra.DuracaoMinutos)}).",
                    agora, cancellationToken);
            }
        }
    }

    private async Task AvaliarRecursoAsync(
        RegraAlerta regra,
        Dictionary<Guid, DispositivoAvaliado> dispositivos,
        List<Alerta> ativos,
        DateTimeOffset agora,
        CancellationToken cancellationToken)
    {
        var duracao = TimeSpan.FromMinutes(regra.DuracaoMinutos);
        var inicio = agora - duracao;
        var limite = regra.LimitePercentual!.Value;
        var janelas = (await repositorio.ResumirJanelaAsync(regra.Tipo, inicio, cancellationToken)).ToDictionary(j => j.DispositivoId);

        foreach (var dispositivo in dispositivos.Values)
        {
            var aberto = Aberto(ativos, dispositivo.Id, regra.Tipo, string.Empty);
            if (!janelas.TryGetValue(dispositivo.Id, out var janela) || !CobreAJanela(janela, inicio, regra.DuracaoMinutos))
            {
                continue; // Sem amostras suficientes (offline ou recém-ligado): não dá para afirmar nada.
            }

            var nome = NomeRecurso(regra.Tipo);
            if (aberto is null && janela.Minimo >= limite)
            {
                await AbrirAsync(dispositivo, regra.Tipo, string.Empty, $"{nome} acima de {limite}%",
                    $"{Maiuscula(nome)} acima de {limite}% há {Minutos(regra.DuracaoMinutos)} " +
                    $"(entre {Percentual(janela.Minimo)} e {Percentual(janela.Maximo)} no período).",
                    agora, cancellationToken);
            }
            else if (aberto is not null && janela.Maximo < limite)
            {
                // Normalizar exige o mesmo tempo abaixo do limite: um pico isolado não fecha e reabre o alerta.
                Resolver(aberto, $"{Maiuscula(nome)} abaixo de {limite}% há {Minutos(regra.DuracaoMinutos)} " +
                    $"(máximo de {Percentual(janela.Maximo)} no período).", agora);
            }
        }
    }

    private async Task AvaliarServicosAsync(
        RegraAlerta regra,
        Dictionary<Guid, DispositivoAvaliado> dispositivos,
        List<ServicoMonitorado> servicos,
        List<Alerta> ativos,
        DateTimeOffset agora,
        CancellationToken cancellationToken)
    {
        var vigiados = servicos.Where(s => dispositivos.ContainsKey(s.DispositivoId)).ToList();
        var online = vigiados.Select(s => s.DispositivoId).Distinct().Where(conexoes.EstaOnline).ToList();
        if (online.Count == 0)
        {
            return; // Offline, o estado dos serviços é desconhecido: o alerta de offline cobre a situação.
        }

        var listas = await leitorServicos.LerAsync(online, cancellationToken);
        foreach (var servico in vigiados)
        {
            if (!listas.TryGetValue(servico.DispositivoId, out var lista))
            {
                continue;
            }

            var estado = lista.FirstOrDefault(s => Iguais(s.Nome, servico.Nome))?.Estado ?? LimitesAlertas.ServicoNaoEncontrado;
            servico.UltimoEstado = estado;
            servico.VerificadoEm = agora;
            var aberto = Aberto(ativos, servico.DispositivoId, TipoAlerta.Servico, servico.Nome);

            if (estado == LimitesAlertas.ServicoEmExecucao)
            {
                servico.ParadoDesde = null;
                if (aberto is not null)
                {
                    Resolver(aberto, $"O serviço {Rotulo(servico)} voltou a rodar.", agora);
                }

                continue;
            }

            servico.ParadoDesde ??= agora;
            var parado = agora - servico.ParadoDesde.Value;
            if (aberto is null && parado >= TimeSpan.FromMinutes(regra.DuracaoMinutos))
            {
                var situacao = estado == LimitesAlertas.ServicoNaoEncontrado ? "não foi encontrado no computador" : $"está {estado}";
                await AbrirAsync(dispositivos[servico.DispositivoId], TipoAlerta.Servico, servico.Nome,
                    $"serviço {servico.Nome} parado",
                    $"O serviço {Rotulo(servico)} {situacao} há {Tempo(parado)} " +
                    $"(regra: fora de execução por {Minutos(regra.DuracaoMinutos)}).",
                    agora, cancellationToken);
            }
        }
    }

    // ---------- Abrir e resolver ----------

    private async Task AbrirAsync(
        DispositivoAvaliado dispositivo,
        TipoAlerta tipo,
        string chave,
        string resumo,
        string descricao,
        DateTimeOffset agora,
        CancellationToken cancellationToken)
    {
        var sistema = await UsuarioSistemaAsync(cancellationToken);
        var alerta = new Alerta
        {
            DispositivoId = dispositivo.Id,
            Tipo = tipo,
            Chave = chave,
            Descricao = descricao,
            AbertoEm = agora
        };

        var chamado = await repositorio.ChamadoEmAbertoDaMesmaSituacaoAsync(dispositivo.Id, tipo, chave, cancellationToken);
        if (chamado is not null)
        {
            chamado.DataAtualizacao = agora;
            Historico(chamado, sistema, TipoHistorico.Comentario, $"O alerta disparou de novo: {descricao}", agora);
        }
        else
        {
            chamado = new Chamado
            {
                Titulo = Cortar($"[Alerta] {dispositivo.Hostname}: {resumo}", 150),
                Descricao = $"{descricao}\n\nChamado aberto automaticamente pelo monitoramento do computador " +
                    $"{dispositivo.Hostname}. Quando a situação normalizar, o alerta é resolvido e isso fica registrado " +
                    "no histórico; se ninguém tiver assumido o chamado até lá, ele é resolvido junto.",
                Status = StatusChamado.Aberto,
                Prioridade = tipo is TipoAlerta.Cpu or TipoAlerta.Memoria ? PrioridadeChamado.Media : PrioridadeChamado.Alta,
                Categoria = await CategoriaAsync(cancellationToken),
                Solicitante = sistema,
                DispositivoId = dispositivo.Id,
                DataAbertura = agora
            };
            Historico(chamado, sistema, TipoHistorico.Abertura,
                $"Chamado aberto automaticamente por um alerta com prioridade {chamado.Prioridade.ToApiString()}.", agora);
            repositorio.Adicionar(chamado);
        }

        alerta.Chamado = chamado;
        repositorio.Adicionar(alerta);
        _mudancas.Add((alerta, true));
        logger.LogInformation("Alerta {Tipo} aberto para {Hostname} ({DispositivoId}): {Descricao}",
            tipo, dispositivo.Hostname, dispositivo.Id, descricao);
    }

    private void Resolver(Alerta alerta, string motivo, DateTimeOffset agora)
    {
        alerta.ResolvidoEm = agora;
        alerta.Resolucao = Cortar(motivo, 300);
        _mudancas.Add((alerta, false));

        // Chamado fechado ou cancelado por alguém: não há o que contar a ele.
        if (alerta.Chamado is not { } chamado || FluxoStatusChamado.EhFinal(chamado.Status))
        {
            return;
        }

        // O usuário de sistema já existe: foi ele que abriu o chamado (SolicitanteId).
        var sistemaId = chamado.SolicitanteId;
        chamado.DataAtualizacao = agora;
        if (chamado.Status == StatusChamado.Aberto && chamado.TecnicoId is null)
        {
            // Ninguém assumiu: o próprio sistema resolve (decisão da 5d). É a única passagem direta de ABERTO para
            // RESOLVIDO; quem resolve à mão passa por EM_ATENDIMENTO.
            chamado.Status = StatusChamado.Resolvido;
            HistoricoPorId(chamado, sistemaId, TipoHistorico.AlteracaoStatus,
                $"Alerta resolvido automaticamente: {motivo} Status alterado de ABERTO para RESOLVIDO (ninguém tinha assumido o chamado).",
                agora);
        }
        else
        {
            HistoricoPorId(chamado, sistemaId, TipoHistorico.Comentario, $"Alerta resolvido automaticamente: {motivo}", agora);
        }
    }

    private async Task AuditarAsync(Dictionary<Guid, DispositivoAvaliado> dispositivos, CancellationToken cancellationToken)
    {
        foreach (var (alerta, abriu) in _mudancas)
        {
            var hostname = dispositivos.TryGetValue(alerta.DispositivoId, out var d) ? d.Hostname : alerta.DispositivoId.ToString();
            var detalhes = abriu
                ? $"Alerta {alerta.Tipo.ToApiString()} aberto em '{hostname}' (chamado #{alerta.ChamadoId}): {alerta.Descricao}"
                : $"Alerta {alerta.Tipo.ToApiString()} resolvido em '{hostname}': {alerta.Resolucao}";
            await auditoria.RegistrarAsync(abriu ? AcoesAuditoria.AlertaAberto : AcoesAuditoria.AlertaResolvido,
                detalhes, null, alerta.DispositivoId, null, cancellationToken);
        }
    }

    /// <summary>
    /// Conta interna que abre os chamados. Criada na primeira vez, com uma senha aleatória que ninguém conhece (e o
    /// login ainda recusa contas de sistema).
    /// </summary>
    private async Task<Usuario> UsuarioSistemaAsync(CancellationToken cancellationToken)
    {
        if (_sistema is not null)
        {
            return _sistema;
        }

        _sistema = await repositorio.ObterUsuarioSistemaAsync(cancellationToken);
        if (_sistema is null)
        {
            _sistema = new Usuario
            {
                Nome = LimitesAlertas.NomeUsuarioSistema,
                Email = LimitesAlertas.EmailUsuarioSistema,
                SenhaHash = senhaHasher.GerarHash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))),
                Perfil = PerfilUsuario.Usuario,
                Ativo = true,
                Sistema = true,
                CriadoEm = timeProvider.GetUtcNow()
            };
            repositorio.Adicionar(_sistema);
        }

        return _sistema;
    }

    /// <summary>
    /// Categoria "Monitoramento": a existente com esse nome (mesmo que o ADMIN a tenha desativado para novos chamados
    /// manuais) ou uma nova na primeira vez.
    /// </summary>
    private async Task<Categoria> CategoriaAsync(CancellationToken cancellationToken)
    {
        if (_categoria is not null)
        {
            return _categoria;
        }

        _categoria = await repositorio.ObterCategoriaPorNomeAsync(LimitesAlertas.NomeCategoriaMonitoramento, cancellationToken);
        if (_categoria is null)
        {
            _categoria = new Categoria
            {
                Nome = LimitesAlertas.NomeCategoriaMonitoramento,
                Descricao = LimitesAlertas.DescricaoCategoriaMonitoramento,
                Ativo = true,
                CriadoEm = timeProvider.GetUtcNow()
            };
            repositorio.Adicionar(_categoria);
        }

        return _categoria;
    }

    // ---------- Apoio ----------

    /// <summary>
    /// A janela tem amostras suficientes para afirmar algo: pelo menos 3/4 dos minutos e a primeira perto do início
    /// (uma amostra perdida não impede o alerta; um computador recém-ligado, sim).
    /// </summary>
    public static bool CobreAJanela(JanelaRecurso janela, DateTimeOffset inicio, int duracaoMinutos) =>
        janela.Amostras >= Math.Max(1, (int)Math.Ceiling(duracaoMinutos * 0.75))
        && janela.Primeira <= inicio + TimeSpan.FromMinutes(2);

    private static RegraAlerta? Ativa(Dictionary<TipoAlerta, RegraAlerta> regras, TipoAlerta tipo) =>
        regras.TryGetValue(tipo, out var regra) && regra.Ativa ? regra : null;

    private static Alerta? Aberto(List<Alerta> ativos, Guid dispositivoId, TipoAlerta tipo, string chave) =>
        ativos.FirstOrDefault(a => a.ResolvidoEm is null && a.DispositivoId == dispositivoId && a.Tipo == tipo && Iguais(a.Chave, chave));

    private static bool Iguais(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static DateTimeOffset Maior(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    /// <summary>"1 minuto", "10 minutos".</summary>
    public static string Minutos(int minutos) => minutos == 1 ? "1 minuto" : $"{minutos} minutos";

    /// <summary>"12 minutos", "5 horas", "3 dias".</summary>
    public static string Tempo(TimeSpan duracao) => duracao switch
    {
        { TotalMinutes: < 2 } => "1 minuto",
        { TotalHours: < 2 } => $"{(int)duracao.TotalMinutes} minutos",
        { TotalDays: < 2 } => $"{(int)duracao.TotalHours} horas",
        _ => $"{(int)duracao.TotalDays} dias"
    };

    private static string NomeRecurso(TipoAlerta tipo) => tipo switch
    {
        TipoAlerta.Cpu => "CPU",
        TipoAlerta.Memoria => "memória",
        _ => "disco mais cheio"
    };

    private static string Maiuscula(string texto) => char.ToUpper(texto[0], PtBr) + texto[1..];

    private static string Percentual(double valor) => valor.ToString("0.#", PtBr) + "%";

    private static string Rotulo(ServicoMonitorado servico) =>
        Iguais(servico.Nome, servico.NomeExibicao) ? $"\"{servico.Nome}\"" : $"\"{servico.NomeExibicao}\" ({servico.Nome})";

    private static string Cortar(string texto, int maximo) => texto.Length <= maximo ? texto : texto[..(maximo - 1)] + "…";

    private static void Historico(Chamado chamado, Usuario autor, TipoHistorico tipo, string descricao, DateTimeOffset agora) =>
        chamado.Historicos.Add(new HistoricoChamado { Usuario = autor, Tipo = tipo, Descricao = descricao, DataRegistro = agora });

    private static void HistoricoPorId(Chamado chamado, int autorId, TipoHistorico tipo, string descricao, DateTimeOffset agora) =>
        chamado.Historicos.Add(new HistoricoChamado { UsuarioId = autorId, Tipo = tipo, Descricao = descricao, DataRegistro = agora });
}

/// <summary>Lê os serviços pelo pedido da 5a, vários computadores ao mesmo tempo (cada um no seu escopo).</summary>
public class LeitorServicosPeloAgente(IServiceScopeFactory escopos, ILogger<LeitorServicosPeloAgente> logger) : ILeitorServicos
{
    private const int Simultaneos = 8;

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<ServicoDispositivo>>> LerAsync(
        IReadOnlyCollection<Guid> dispositivos, CancellationToken cancellationToken)
    {
        var listas = new System.Collections.Concurrent.ConcurrentDictionary<Guid, IReadOnlyList<ServicoDispositivo>>();
        await Parallel.ForEachAsync(dispositivos,
            new ParallelOptions { MaxDegreeOfParallelism = Simultaneos, CancellationToken = cancellationToken },
            async (id, ct) =>
            {
                try
                {
                    await using var escopo = escopos.CreateAsyncScope();
                    var gerenciamento = escopo.ServiceProvider.GetRequiredService<IGerenciamentoRemotoService>();
                    listas[id] = (await gerenciamento.ListarServicosAsync(id, ct)).Servicos;
                }
                catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    // Sem resposta, ocupado ou caiu agora: nesta rodada o estado fica como estava.
                    logger.LogInformation("Alertas: serviços de {DispositivoId} não lidos nesta rodada: {Erro}", id, e.Message);
                }
            });
        return listas;
    }
}
