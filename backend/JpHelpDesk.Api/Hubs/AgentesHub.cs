using System.ComponentModel.DataAnnotations;
using JpHelpDesk.Api.DTOs.AcessoRemoto;
using JpHelpDesk.Api.DTOs.Agentes;
using JpHelpDesk.Api.DTOs.Arquivos;
using JpHelpDesk.Api.DTOs.Gerenciamento;
using JpHelpDesk.Api.DTOs.Metricas;
using JpHelpDesk.Api.Exceptions;
using JpHelpDesk.Api.Infrastructure.Authentication;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Repositories;
using JpHelpDesk.Api.Services.Agentes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace JpHelpDesk.Api.Hubs;

/// <summary>
/// Canal WSS persistente entre o Windows Agent e o backend (SignalR sobre WebSocket/TLS).
/// Só aceita tokens de agente (esquema e política próprios); usuários do HelpDesk não entram aqui.
/// </summary>
[Authorize(Policy = Politicas.Agente)]
public class AgentesHub(
    IDispositivoRepository dispositivos,
    ConexoesAgentes conexoes,
    IComandoRemotoService comandos,
    ISessaoRemotaService sessoes,
    IGerenciamentoRemotoService gerenciamento,
    IArquivosRemotosService arquivos,
    IMetricasService metricas,
    PedidosAgente pedidos,
    TimeProvider timeProvider,
    ILogger<AgentesHub> logger) : Hub
{
    public const string Rota = "/hubs/agentes";

    /// <summary>Máximo de registros de log aceitos por chamada.</summary>
    public const int MaximoLogsPorEnvio = 50;

    private static readonly HashSet<string> NiveisAceitos = ["WARNING", "ERROR", "CRITICAL"];

    public override async Task OnConnectedAsync()
    {
        var id = DispositivoId();
        conexoes.Conectar(id, Context.ConnectionId, Context.Abort);

        // Revogação concorrente: se o ADMIN revogou entre a validação do token e o registro acima,
        // o "derrubar" da revogação não encontrou esta conexão — então ela mesma se encerra aqui.
        await GarantirAtivoAsync(id);

        await dispositivos.RegistrarContatoAsync(id, timeProvider.GetUtcNow(), Ip(), Context.ConnectionAborted);
        logger.LogInformation("Agente {DispositivoId} conectado ({ConexaoId})", id, Context.ConnectionId);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var id = DispositivoId();
        conexoes.Desconectar(id, Context.ConnectionId);

        // O agente encerra o comando em andamento quando perde o canal; aqui o registro acompanha.
        await comandos.InterromperDaConexaoAsync(Context.ConnectionId, CancellationToken.None);
        await sessoes.InterromperDaConexaoAsync(Context.ConnectionId, CancellationToken.None);
        pedidos.FalharDaConexao(Context.ConnectionId);
        logger.LogInformation("Agente {DispositivoId} desconectado ({ConexaoId}): {Motivo}",
            id, Context.ConnectionId, exception?.Message ?? "encerramento normal");
        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>
    /// Sinal de vida periódico do agente. Também confere se o dispositivo continua ativo:
    /// revogado, a conexão é encerrada.
    /// </summary>
    public async Task<DateTimeOffset> Heartbeat()
    {
        var id = DispositivoId();
        await GarantirAtivoAsync(id);

        var agora = timeProvider.GetUtcNow();
        await dispositivos.RegistrarContatoAsync(id, agora, Ip(), Context.ConnectionAborted);
        return agora;
    }

    /// <summary>Atualiza hostname, sistema operacional, versão do agente etc. (enviado a cada conexão).</summary>
    public async Task AtualizarIdentificacao(IdentificacaoAgente dados)
    {
        var id = DispositivoId();
        Validar(dados);

        var dispositivo = await dispositivos.ObterPorIdAsync(id, Context.ConnectionAborted);
        if (dispositivo is not { Ativo: true })
        {
            Context.Abort();
            throw new HubException("Dispositivo revogado.");
        }

        AgenteService.AplicarIdentificacao(dispositivo, dados);
        await dispositivos.SalvarAlteracoesAsync(Context.ConnectionAborted);
        conexoes.InformarSessoes(id, Context.ConnectionId, dados.Sessoes ?? []);
    }

    /// <summary>Logs remotos: o agente envia avisos e erros; o log completo fica no arquivo local.</summary>
    public async Task EnviarLogs(IReadOnlyList<LogAgenteEntrada> logs)
    {
        if (logs.Count == 0)
        {
            return;
        }

        if (logs.Count > MaximoLogsPorEnvio)
        {
            throw new HubException($"Envie no máximo {MaximoLogsPorEnvio} registros por vez.");
        }

        var id = DispositivoId();
        await GarantirAtivoAsync(id);

        var agora = timeProvider.GetUtcNow();
        dispositivos.AdicionarLogs(logs
            .Where(l => NiveisAceitos.Contains(l.Nivel?.ToUpperInvariant() ?? string.Empty))
            .Select(l => new LogAgente
            {
                DispositivoId = id,
                Nivel = l.Nivel.ToUpperInvariant(),
                Origem = Limitar(l.Origem, 200),
                Mensagem = Limitar(l.Mensagem, 2000),
                OcorridoEm = l.OcorridoEm,
                RecebidoEm = agora
            }));
        await dispositivos.SalvarAlteracoesAsync(Context.ConnectionAborted);
    }

    // ---------- Monitoramento contínuo (Fase 5c) ----------

    /// <summary>Lote de amostras (uma por minuto). Amostras fora das regras são descartadas sem recusar o lote.</summary>
    public async Task EnviarMetricas(IReadOnlyList<AmostraMetricasAgente?> amostras)
    {
        if (amostras.Count == 0)
        {
            return;
        }

        var id = DispositivoId();
        await GarantirAtivoAsync(id);

        try
        {
            await metricas.RegistrarAsync(id, amostras, Context.ConnectionAborted);
        }
        catch (RegraNegocioException e)
        {
            throw new HubException(e.Message);
        }
    }

    // ---------- Terminal remoto (Fase 3) ----------

    /// <summary>O agente começou a executar. false = não execute (o comando foi cancelado antes de começar).</summary>
    public async Task<bool> IniciarComando(Guid comandoId)
    {
        var id = DispositivoId();
        await GarantirAtivoAsync(id);
        return await comandos.IniciarAsync(id, comandoId, Context.ConnectionAborted);
    }

    /// <summary>Trecho de saída (stdout/stderr) do comando em execução.</summary>
    public async Task EnviarSaidaComando(SaidaComandoAgente saida)
    {
        Validar(saida);
        await comandos.AdicionarSaidaAsync(DispositivoId(), saida, Context.ConnectionAborted);
    }

    /// <summary>Fim do comando: status, código de saída e se a saída foi truncada.</summary>
    public async Task FinalizarComando(FinalizacaoComandoAgente finalizacao)
    {
        Validar(finalizacao);
        await comandos.FinalizarAsync(DispositivoId(), finalizacao, Context.ConnectionAborted);
    }

    // ---------- Acesso remoto (Fase 4) ----------

    /// <summary>Situação da sessão: aguardando aceite, conectando, ativa, recusada, encerrada ou falhou.</summary>
    public async Task AtualizarSessaoRemota(AtualizacaoSessaoAgente atualizacao)
    {
        Validar(atualizacao);
        await sessoes.AtualizarPeloAgenteAsync(DispositivoId(), atualizacao, Context.ConnectionAborted);
    }

    /// <summary>Oferta SDP ou candidato ICE do agente (repassado só ao técnico dono da sessão).</summary>
    public async Task EnviarSinalSessaoRemota(SinalSessaoRequest sinal)
    {
        Validar(sinal);
        await sessoes.EnviarSinalDoAgenteAsync(DispositivoId(), sinal, Context.ConnectionAborted);
    }

    // ---------- Processos e serviços (Fase 5) ----------

    /// <summary>Resposta ao pedido "ListarProcessos" (aceita só do dispositivo que recebeu o pedido).</summary>
    public void ResponderProcessos(ListaProcessosAgente lista)
    {
        Validar(lista);
        gerenciamento.ReceberProcessos(DispositivoId(), lista);
    }

    /// <summary>Resposta ao pedido "ListarServicos".</summary>
    public void ResponderServicos(ListaServicosAgente lista)
    {
        Validar(lista);
        gerenciamento.ReceberServicos(DispositivoId(), lista);
    }

    /// <summary>Resultado de "ExecutarAcaoGerenciamento" (encerrar processo, iniciar/parar/reiniciar serviço).</summary>
    public void ResponderAcaoGerenciamento(ResultadoAcaoAgente resultado)
    {
        Validar(resultado);
        gerenciamento.ReceberResultado(DispositivoId(), resultado);
    }

    // ---------- Arquivos (Fase 5) ----------

    /// <summary>Resposta a um "PedidoArquivo" (lista de pasta, abertura, bloco, conclusão), só do dispositivo que recebeu o pedido.</summary>
    public void ResponderArquivo(RespostaArquivoAgente resposta)
    {
        Validar(resposta);
        arquivos.ReceberResposta(DispositivoId(), resposta);
    }

    private async Task GarantirAtivoAsync(Guid id)
    {
        if (!await dispositivos.EstaAtivoAsync(id, Context.ConnectionAborted))
        {
            Context.Abort();
            throw new HubException("Dispositivo revogado.");
        }
    }

    private Guid DispositivoId() =>
        Guid.Parse(Context.User!.FindFirst(AgenteTokenService.Claims.DispositivoId)!.Value);

    private string? Ip() => Context.GetHttpContext()?.Connection.RemoteIpAddress?.ToString();

    /// <summary>O SignalR não valida DataAnnotations sozinho (o [ApiController] só vale para controllers).</summary>
    private static void Validar(object dados)
    {
        var erros = new List<ValidationResult>();
        if (!Validator.TryValidateObject(dados, new ValidationContext(dados), erros, validateAllProperties: true))
        {
            throw new HubException(string.Join(" ", erros.Select(e => e.ErrorMessage)));
        }
    }

    private static string Limitar(string? texto, int maximo) =>
        string.IsNullOrEmpty(texto) ? "-" : texto.Length > maximo ? texto[..maximo] : texto;
}
