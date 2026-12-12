using HelpDesk.Agent.Communication;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Core.Contratos;
using Microsoft.Extensions.Logging.Abstractions;

namespace HelpDesk.Agent.Tests.Communication;

/// <summary>Orquestração de processos e serviços no agente: trava local, validação, uma ação por vez (ADR-020).</summary>
public sealed class GerenciamentoRemotoTests
{
    private readonly ConfiguracaoEmMemoria _config = new("https://helpdesk.empresa.com/", null);
    private readonly GerenciadorDeTeste _sistema = new();
    private readonly CanalGerenciamentoDeTeste _canal = new();
    private readonly GerenciamentoRemoto _gerenciamento;

    public GerenciamentoRemotoTests()
    {
        _gerenciamento = new GerenciamentoRemoto(_sistema, new TravaGerenciamentoRemoto(_config), NullLogger<GerenciamentoRemoto>.Instance);
    }

    private void Liberar(bool liberado) => _config.Atual = _config.Atual with { GerenciamentoRemoto = liberado };

    private static AcaoGerenciamentoAgente Parar(string servico = "Spooler") =>
        new(Guid.NewGuid(), AcoesGerenciamento.PararServico, servico, null, null, null);

    [Fact]
    public async Task Listas_respondem_com_o_mesmo_pedido_mesmo_com_a_trava_bloqueada()
    {
        var p = Guid.NewGuid();
        var s = Guid.NewGuid();

        _gerenciamento.ReceberListaProcessos(new PedidoListaAgente(p), _canal, CancellationToken.None);
        _gerenciamento.ReceberListaServicos(new PedidoListaAgente(s), _canal, CancellationToken.None);

        var processos = await _canal.EsperarAsync<ListaProcessosAgente>();
        var servicos = await _canal.EsperarAsync<ListaServicosAgente>();
        Assert.Equal(p, processos.PedidoId);
        Assert.Null(processos.Erro);
        Assert.Equal("notepad.exe", Assert.Single(processos.Processos).Nome);
        Assert.Equal(s, servicos.PedidoId);
        Assert.Equal("Spooler", Assert.Single(servicos.Servicos).Nome);
    }

    [Fact]
    public async Task Falha_na_lista_vira_erro_na_resposta()
    {
        _sistema.FalhaLista = new InvalidOperationException("WTS indisponível");

        _gerenciamento.ReceberListaProcessos(new PedidoListaAgente(Guid.NewGuid()), _canal, CancellationToken.None);

        var resposta = await _canal.EsperarAsync<ListaProcessosAgente>();
        Assert.Empty(resposta.Processos);
        Assert.Contains("WTS indisponível", resposta.Erro);
    }

    [Fact]
    public async Task Acao_com_a_trava_bloqueada_e_recusada_sem_tocar_no_sistema()
    {
        var acao = Parar();

        _gerenciamento.ReceberAcao(acao, _canal, CancellationToken.None);

        var resultado = await _canal.EsperarAsync<ResultadoAcaoAgente>();
        Assert.Equal(acao.PedidoId, resultado.PedidoId);
        Assert.False(resultado.Sucesso);
        Assert.Contains("não está liberado", resultado.Mensagem);
        Assert.Empty(_sistema.Acoes);
    }

    [Fact]
    public async Task Acao_liberada_chega_ao_sistema_e_o_resultado_volta()
    {
        Liberar(true);
        var acao = new AcaoGerenciamentoAgente(Guid.NewGuid(), AcoesGerenciamento.EncerrarProcesso, null, 1234, "notepad.exe",
            DateTimeOffset.Parse("2026-12-12T10:00:00Z"));

        _gerenciamento.ReceberAcao(acao, _canal, CancellationToken.None);

        var resultado = await _canal.EsperarAsync<ResultadoAcaoAgente>();
        Assert.True(resultado.Sucesso);
        Assert.Equal("Feito.", resultado.Mensagem);
        Assert.Equal(EstadosServico.Parado, resultado.EstadoServico);
        Assert.Equal("ENCERRAR_PROCESSO 1234 notepad.exe 2026-12-12T10:00:00.0000000+00:00", Assert.Single(_sistema.Acoes));
    }

    [Fact]
    public async Task Trava_e_lida_a_cada_pedido()
    {
        Liberar(true);
        _gerenciamento.ReceberAcao(Parar(), _canal, CancellationToken.None);
        await _canal.EsperarAsync<ResultadoAcaoAgente>(r => r.Sucesso);

        Liberar(false);
        _gerenciamento.ReceberAcao(Parar(), _canal, CancellationToken.None);

        await _canal.EsperarAsync<ResultadoAcaoAgente>(r => !r.Sucesso);
        Assert.Single(_sistema.Acoes);
    }

    [Theory]
    [InlineData("FORMATAR_DISCO", "Spooler", null, null)]
    [InlineData(AcoesGerenciamento.PararServico, "", null, null)]
    [InlineData(AcoesGerenciamento.PararServico, "..\\Spooler", null, null)]
    [InlineData(AcoesGerenciamento.PararServico, "Spo\nler", null, null)]
    [InlineData(AcoesGerenciamento.EncerrarProcesso, null, 0, "notepad.exe")]
    [InlineData(AcoesGerenciamento.EncerrarProcesso, null, 1234, null)]
    public async Task Pedido_invalido_e_recusado_antes_do_sistema(string acao, string? servico, int? pid, string? nome)
    {
        Liberar(true);

        _gerenciamento.ReceberAcao(new AcaoGerenciamentoAgente(Guid.NewGuid(), acao, servico, pid, nome, null), _canal, CancellationToken.None);

        var resultado = await _canal.EsperarAsync<ResultadoAcaoAgente>();
        Assert.False(resultado.Sucesso);
        Assert.Empty(_sistema.Acoes);
    }

    [Fact]
    public async Task Uma_acao_por_vez()
    {
        Liberar(true);
        _sistema.Liberar.Reset();
        var primeira = Parar();
        _gerenciamento.ReceberAcao(primeira, _canal, CancellationToken.None);
        await Esperar.AteAsync(() => !_sistema.Acoes.IsEmpty, TimeSpan.FromSeconds(5));

        var segunda = Parar("W32Time");
        _gerenciamento.ReceberAcao(segunda, _canal, CancellationToken.None);
        var recusada = await _canal.EsperarAsync<ResultadoAcaoAgente>(r => r.PedidoId == segunda.PedidoId);
        _sistema.Liberar.Set();

        Assert.False(recusada.Sucesso);
        Assert.Contains("Outra ação", recusada.Mensagem);
        Assert.True((await _canal.EsperarAsync<ResultadoAcaoAgente>(r => r.PedidoId == primeira.PedidoId)).Sucesso);
        Assert.Single(_sistema.Acoes);
    }
}
