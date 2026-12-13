using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using HelpDesk.Agent.Communication;
using HelpDesk.Agent.Core.Armazenamento;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Identidade;
using HelpDesk.Agent.Core.Sistema;
using JpHelpDesk.Api.Services.Agentes;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace JpHelpDesk.Api.Tests.Integracao;

/// <summary>
/// Contrato agente ↔ backend: o AgenteRuntime real do Windows Agent (HelpDesk.Agent.Communication)
/// contra a API real. Só a chave (em memória em vez do CNG) e o transporte (servidor em memória
/// em vez de rede) são substituídos.
/// </summary>
public class AgenteRealTests(ApiFactory api)
{
    [Fact]
    public async Task Agente_registra_conecta_aparece_online_e_apaga_o_token()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api);

        await agente.EsperarSituacaoAsync(SituacaoAgente.Conectado);

        Assert.Null(agente.Configuracao.Atual.TokenRegistro);
        Assert.NotNull(agente.Estado.Atual);
        await Esperar.AteAsync(async () => (await agente.ObterComoEquipeAsync()).GetProperty("online").GetBoolean());
        var dispositivo = await agente.ObterComoEquipeAsync();
        Assert.Equal("PC-AGENTE-REAL", dispositivo.GetProperty("hostname").GetString());
        Assert.Equal("Server", dispositivo.GetProperty("tipoInstalacao").GetString());
    }

    [Fact]
    public async Task Heartbeat_atualiza_o_ultimo_contato_e_logs_chegam_ao_servidor()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api, heartbeatSegundos: 1);
        await agente.EsperarSituacaoAsync(SituacaoAgente.Conectado);
        // O servidor grava o primeiro contato no OnConnectedAsync, logo após o handshake.
        await Esperar.AteAsync(async () =>
            (await agente.ObterComoEquipeAsync()).GetProperty("ultimoContatoEm").ValueKind == JsonValueKind.String);
        var primeiroContato = (await agente.ObterComoEquipeAsync()).GetProperty("ultimoContatoEm").GetDateTimeOffset();

        agente.Logs.Enfileirar(new LogAgenteEntrada("ERROR", "Teste.Real", "Falha enviada pelo agente real", DateTimeOffset.UtcNow));

        await Esperar.AteAsync(async () =>
            (await agente.ObterComoEquipeAsync()).GetProperty("ultimoContatoEm").GetDateTimeOffset() > primeiroContato);
        await Esperar.AteAsync(async () =>
        {
            var logs = await agente.ListarLogsAsync();
            return logs.Any(l => l.GetProperty("mensagem").GetString() == "Falha enviada pelo agente real");
        });
    }

    [Fact]
    public async Task Queda_da_conexao_reconecta_automaticamente()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api);
        await agente.EsperarSituacaoAsync(SituacaoAgente.Conectado);
        await Esperar.AteAsync(async () => (await agente.ObterComoEquipeAsync()).GetProperty("online").GetBoolean());
        Assert.Equal(1, agente.Runtime.ConexoesEstabelecidas);

        // Simula a queda da rede: o servidor perde a conexão sem que o dispositivo seja revogado.
        var conexoes = api.Services.GetRequiredService<ConexoesAgentes>();
        Assert.Equal(1, conexoes.Derrubar(agente.Runtime.DispositivoId!.Value));

        await Esperar.AteAsync(() => Task.FromResult(agente.Runtime.ConexoesEstabelecidas == 2));
        await agente.EsperarSituacaoAsync(SituacaoAgente.Conectado);
        await Esperar.AteAsync(async () => (await agente.ObterComoEquipeAsync()).GetProperty("online").GetBoolean());
    }

    [Fact]
    public async Task Revogado_pelo_admin_o_agente_para_e_nao_reconecta()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api);
        await agente.EsperarSituacaoAsync(SituacaoAgente.Conectado);
        await Esperar.AteAsync(async () => (await agente.ObterComoEquipeAsync()).GetProperty("online").GetBoolean());

        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        await (await admin.DeleteAsync($"/api/dispositivos/{agente.Runtime.DispositivoId}")).EsperarAsync(HttpStatusCode.NoContent);

        await agente.EsperarSituacaoAsync(SituacaoAgente.Revogado);
        Assert.Equal(1, agente.Runtime.ConexoesEstabelecidas);
        Assert.False((await agente.ObterComoEquipeAsync()).GetProperty("online").GetBoolean());
    }

    // ---------- Inventário (Fase 2) ----------

    [Fact]
    public async Task Agente_envia_inventario_ao_conectar_e_a_equipe_ve()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api);
        await agente.EsperarSituacaoAsync(SituacaoAgente.Conectado);

        var inventario = await agente.EsperarInventarioAsync();

        Assert.Equal("Lenovo", inventario.GetProperty("hardware").GetProperty("fabricante").GetString());
        Assert.Equal("Visual Studio Code", inventario.GetProperty("softwares")[0].GetProperty("nome").GetString());
        Assert.Equal(1, agente.Runtime.InventariosEnviados);
    }

    [Fact]
    public async Task Pedido_do_tecnico_faz_o_agente_coletar_e_enviar_de_novo()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api);
        await agente.EsperarSituacaoAsync(SituacaoAgente.Conectado);
        var primeiro = (await agente.EsperarInventarioAsync()).GetProperty("recebidoEm").GetDateTimeOffset();
        await Esperar.AteAsync(async () => (await agente.ObterComoEquipeAsync()).GetProperty("online").GetBoolean());

        var tecnico = await api.ClienteComoAsync(ApiFactory.Tecnico);
        await (await tecnico.PostAsync($"/api/dispositivos/{agente.Runtime.DispositivoId}/inventario/solicitacoes", null))
            .EsperarAsync(HttpStatusCode.Accepted);

        // Mesmo sem mudança na máquina, o pedido do técnico sempre gera envio.
        await Esperar.AteAsync(async () =>
            (await agente.EsperarInventarioAsync()).GetProperty("recebidoEm").GetDateTimeOffset() > primeiro);
        Assert.Equal(2, agente.Runtime.InventariosEnviados);
    }

    [Fact]
    public async Task Coleta_periodica_so_envia_quando_algo_muda()
    {
        // Intervalo de ~0,5 s para o teste (produção: 6 h).
        await using var agente = await AgenteEmExecucao.IniciarAsync(api, intervaloInventarioHoras: 0.5 / 3600);
        await agente.EsperarSituacaoAsync(SituacaoAgente.Conectado);
        await agente.EsperarInventarioAsync();

        await Esperar.AteAsync(() => Task.FromResult(agente.Coletor.Coletas >= 4));
        Assert.Equal(1, agente.Runtime.InventariosEnviados); // várias coletas, nenhuma mudança, nenhum reenvio

        agente.Coletor.Programa = "Visual Studio Code 2";
        await Esperar.AteAsync(() => Task.FromResult(agente.Runtime.InventariosEnviados == 2));
        await Esperar.AteAsync(async () =>
            (await agente.EsperarInventarioAsync()).GetProperty("softwares")[0].GetProperty("nome").GetString() == "Visual Studio Code 2");
    }

    // ---------- Acesso remoto (Fase 4) ----------

    [Fact]
    public async Task Sinalizacao_do_acesso_remoto_passa_entre_o_navegador_e_o_agente_real_nos_dois_sentidos()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api);
        await agente.EsperarSituacaoAsync(SituacaoAgente.Conectado);
        await Esperar.AteAsync(async () => (await agente.ObterComoEquipeAsync()).GetProperty("online").GetBoolean());
        await using var tecnico = await TecnicoAcessoRemoto.ConectarAsync(api, ApiFactory.Tecnico);

        var iniciada = await tecnico.IniciarAsync(agente.Runtime.DispositivoId!.Value, "Contrato do acesso remoto");
        var sessaoId = iniciada.GetProperty("sessao").GetProperty("id").GetGuid();

        // O pedido chega ao runtime real com os campos do contrato.
        await Esperar.AteAsync(() => Task.FromResult(agente.AcessoRemoto.Pedido is not null));
        Assert.Equal(new SessaoRemotaAgente(sessaoId, "Técnico de Suporte", "Contrato do acesso remoto", []),
            agente.AcessoRemoto.Pedido! with { ServidoresIce = [] });

        // Agente → navegador: estados e oferta.
        await tecnico.EsperarStatusAsync("CONECTANDO");
        await Esperar.AteAsync(() => Task.FromResult(tecnico.Sinais.Any(s => s.GetProperty("tipo").GetString() == "offer")));
        Assert.Equal("v=0 oferta-do-agente", tecnico.Sinais.First().GetProperty("sdp").GetString());
        Assert.Equal(@"EMPRESA\joao", tecnico.Atualizacoes.Last().GetProperty("usuarioLocal").GetString());

        // Navegador → agente: resposta e candidato.
        await tecnico.Conexao.InvokeAsync("EnviarSinal", new { sessaoId, tipo = "answer", sdp = "v=0 resposta" });
        await tecnico.Conexao.InvokeAsync("EnviarSinal", new { sessaoId, tipo = "candidate", candidato = "candidate:9 1 udp 1 10.0.0.9 6000 typ host", sdpMid = "0", sdpMLineIndex = 0 });
        await Esperar.AteAsync(() => Task.FromResult(agente.AcessoRemoto.Sinais.Count == 2));
        Assert.Equal(new SinalSessaoRemota(sessaoId, TiposSinal.Resposta, "v=0 resposta", null, null, null), agente.AcessoRemoto.Sinais.First());
        Assert.Equal(new SinalSessaoRemota(sessaoId, TiposSinal.Candidato, null, "candidate:9 1 udp 1 10.0.0.9 6000 typ host", "0", 0),
            agente.AcessoRemoto.Sinais.Last());
        await tecnico.EsperarStatusAsync("ATIVA");

        // Encerrar no navegador chega ao agente, que confirma.
        await tecnico.Conexao.InvokeAsync("EncerrarSessao", sessaoId);
        await Esperar.AteAsync(() => Task.FromResult(agente.AcessoRemoto.Encerradas.Contains(sessaoId)));
        Assert.Equal("ENCERRADA", (await tecnico.EsperarStatusAsync("ENCERRADA")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Sessoes_do_Windows_do_agente_real_chegam_ao_servidor_mudancas_vao_no_heartbeat_e_a_escolha_volta()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api, heartbeatSegundos: 1);
        agente.AcessoRemoto.SessoesWindows =
        [
            new SessaoWindowsAgente(1, @"EMPRESA\joao", TiposSessaoWindows.Console, EstadosSessaoWindows.Ativa)
        ];
        await agente.EsperarSituacaoAsync(SituacaoAgente.Conectado);
        await Esperar.AteAsync(async () => (await agente.ObterComoEquipeAsync()).GetProperty("sessoesWindows").GetArrayLength() == 1);

        // Alguém entrou por RDP: o agente percebe no heartbeat e informa de novo.
        agente.AcessoRemoto.SessoesWindows =
        [
            .. agente.AcessoRemoto.SessoesWindows,
            new SessaoWindowsAgente(2, @"EMPRESA\maria", TiposSessaoWindows.Rdp, EstadosSessaoWindows.Ativa)
        ];
        await Esperar.AteAsync(async () => (await agente.ObterComoEquipeAsync()).GetProperty("sessoesWindows").GetArrayLength() == 2);

        await using var tecnico = await TecnicoAcessoRemoto.ConectarAsync(api, ApiFactory.Tecnico);
        await tecnico.IniciarAsync(agente.Runtime.DispositivoId!.Value, "Sessão RDP da Maria", sessaoWindows: 2);
        await Esperar.AteAsync(() => Task.FromResult(agente.AcessoRemoto.Pedido is not null));
        Assert.Equal(2, agente.AcessoRemoto.Pedido!.SessaoWindows);
    }

    // ---------- Terminal remoto (Fase 3) ----------

    [Fact]
    public async Task Terminal_executa_no_agente_real_e_o_tecnico_ve_saida_e_resultado()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api, terminal: true);
        await EsperarTerminalAsync(agente, liberado: true);
        var tecnico = await TecnicoComTerminalAsync();

        var criado = await (await tecnico.PostAsJsonAsync($"/api/dispositivos/{agente.Runtime.DispositivoId}/comandos",
            new { shell = "CMD", comando = "echo olá", motivo = "Teste de contrato" })).EsperarAsync(HttpStatusCode.Accepted);

        var final = await EsperarFimAsync(tecnico, agente, criado.GetProperty("id").GetGuid());
        Assert.Equal("CONCLUIDO", final.GetProperty("comando").GetProperty("status").GetString());
        Assert.Equal(0, final.GetProperty("comando").GetProperty("codigoSaida").GetInt32());
        Assert.Equal(new PedidoProcesso("CMD", "echo olá"), agente.Processo.Ultimo);

        var saidas = final.GetProperty("saidas").EnumerateArray().ToList();
        Assert.Contains(saidas, s => s.GetProperty("fluxo").GetString() == "SAIDA" && s.GetProperty("texto").GetString() == "olá\r\n");
        Assert.Contains(saidas, s => s.GetProperty("fluxo").GetString() == "ERRO" && s.GetProperty("texto").GetString() == "aviso\r\n");
    }

    [Fact]
    public async Task Trava_local_desligada_no_agente_recusa_mesmo_se_o_servidor_mandar()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api, terminal: true);
        await EsperarTerminalAsync(agente, liberado: true);
        var tecnico = await TecnicoComTerminalAsync();

        // O administrador da máquina bloqueia; o servidor ainda não soube (próximo heartbeat).
        agente.Configuracao.Atual = agente.Configuracao.Atual with { TerminalRemoto = false };

        var criado = await (await tecnico.PostAsJsonAsync($"/api/dispositivos/{agente.Runtime.DispositivoId}/comandos",
            new { shell = "POWERSHELL", comando = "Get-Date", motivo = "Teste de contrato" })).EsperarAsync(HttpStatusCode.Accepted);

        var final = await EsperarFimAsync(tecnico, agente, criado.GetProperty("id").GetGuid());
        Assert.Equal("RECUSADO", final.GetProperty("comando").GetProperty("status").GetString());
        Assert.Null(agente.Processo.Ultimo);
    }

    [Fact]
    public async Task Mudanca_da_trava_local_chega_ao_painel_no_heartbeat()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api, heartbeatSegundos: 1);
        await EsperarTerminalAsync(agente, liberado: false);

        agente.Configuracao.Atual = agente.Configuracao.Atual with { TerminalRemoto = true };

        await EsperarTerminalAsync(agente, liberado: true);
    }

    [Fact]
    public async Task Trava_do_acesso_nao_assistido_chega_ao_painel_e_independe_da_do_terminal()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api, heartbeatSegundos: 1, terminal: true);
        await EsperarTerminalAsync(agente, liberado: true);
        Assert.False((await agente.ObterComoEquipeAsync()).GetProperty("acessoNaoAssistidoHabilitado").GetBoolean());

        agente.Configuracao.Atual = agente.Configuracao.Atual with { AcessoNaoAssistido = true };
        await Esperar.AteAsync(async () => (await agente.ObterComoEquipeAsync()).GetProperty("acessoNaoAssistidoHabilitado").GetBoolean(),
            segundos: 15);
        Assert.True((await agente.ObterComoEquipeAsync()).GetProperty("terminalRemotoHabilitado").GetBoolean());

        agente.Configuracao.Atual = agente.Configuracao.Atual with { AcessoNaoAssistido = false };
        await Esperar.AteAsync(async () => !(await agente.ObterComoEquipeAsync()).GetProperty("acessoNaoAssistidoHabilitado").GetBoolean(),
            segundos: 15);
    }

    [Fact]
    public async Task Pedido_nao_assistido_com_controle_chega_ao_agente_real_com_os_dois_campos()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api, heartbeatSegundos: 1);
        agente.Configuracao.Atual = agente.Configuracao.Atual with { AcessoNaoAssistido = true };
        await Esperar.AteAsync(async () => agente.Runtime.DispositivoId is not null
            && (await agente.ObterComoEquipeAsync()).GetProperty("acessoNaoAssistidoHabilitado").GetBoolean(), segundos: 15);
        var (tecnicoId, email) = await api.CriarUsuarioAsync("TECNICO");
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        await (await admin.PutAsJsonAsync($"/api/usuarios/{tecnicoId}/acesso-nao-assistido", new { permitido = true })).EsperarAsync(HttpStatusCode.OK);
        await using var tecnico = await TecnicoAcessoRemoto.ConectarAsync(api, email);

        var iniciada = await tecnico.Conexao.InvokeAsync<JsonElement>("IniciarSessao",
            new { dispositivoId = agente.Runtime.DispositivoId, motivo = "Contrato do não assistido", controle = true, naoAssistido = true });

        await Esperar.AteAsync(() => Task.FromResult(agente.AcessoRemoto.Pedido is not null));
        var pedido = agente.AcessoRemoto.Pedido!;
        Assert.Equal(iniciada.GetProperty("sessao").GetProperty("id").GetGuid(), pedido.SessaoId);
        Assert.True(pedido.NaoAssistido);
        Assert.True(pedido.Controle);
    }

    [Fact]
    public async Task Cancelamento_pelo_tecnico_encerra_o_processo_no_agente_real()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api, terminal: true);
        agente.Processo.Demorado = true;
        await EsperarTerminalAsync(agente, liberado: true);
        var tecnico = await TecnicoComTerminalAsync();
        var rota = $"/api/dispositivos/{agente.Runtime.DispositivoId}/comandos";
        var criado = await (await tecnico.PostAsJsonAsync(rota,
            new { shell = "CMD", comando = "ping -t 127.0.0.1", motivo = "Teste de contrato" })).EsperarAsync(HttpStatusCode.Accepted);
        var comandoId = criado.GetProperty("id").GetGuid();
        await Esperar.AteAsync(async () => (await ObterComandoAsync(tecnico, agente, comandoId))
            .GetProperty("comando").GetProperty("status").GetString() == "EXECUTANDO", segundos: 15);

        await (await tecnico.PostAsync($"{rota}/{comandoId}/cancelamento", null)).EsperarAsync(HttpStatusCode.Accepted);

        var final = await EsperarFimAsync(tecnico, agente, comandoId);
        Assert.Equal("CANCELADO", final.GetProperty("comando").GetProperty("status").GetString());
        Assert.Contains(final.GetProperty("saidas").EnumerateArray(), s => s.GetProperty("texto").GetString() == "olá\r\n");
    }

    private static Task EsperarTerminalAsync(AgenteEmExecucao agente, bool liberado) =>
        Esperar.AteAsync(async () =>
            agente.Runtime.DispositivoId is not null
            && agente.Runtime.Situacao == SituacaoAgente.Conectado
            && (await agente.ObterComoEquipeAsync()).GetProperty("terminalRemotoHabilitado").GetBoolean() == liberado,
            segundos: 15);

    private async Task<HttpClient> TecnicoComTerminalAsync()
    {
        var (id, email) = await api.CriarUsuarioAsync("TECNICO");
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        await (await admin.PutAsJsonAsync($"/api/usuarios/{id}/terminal-remoto", new { permitido = true })).EsperarAsync(HttpStatusCode.OK);
        return await api.ClienteComoAsync(email);
    }

    private static async Task<JsonElement> ObterComandoAsync(HttpClient cliente, AgenteEmExecucao agente, Guid comandoId) =>
        await (await cliente.GetAsync($"/api/dispositivos/{agente.Runtime.DispositivoId}/comandos/{comandoId}")).EsperarAsync(HttpStatusCode.OK);

    private static async Task<JsonElement> EsperarFimAsync(HttpClient cliente, AgenteEmExecucao agente, Guid comandoId)
    {
        JsonElement final = default;
        await Esperar.AteAsync(async () =>
        {
            final = await ObterComandoAsync(cliente, agente, comandoId);
            return final.GetProperty("comando").GetProperty("status").GetString() is not ("PENDENTE" or "EXECUTANDO");
        }, segundos: 15);
        return final;
    }

    [Fact]
    public async Task Processos_e_servicos_vao_e_voltam_pelo_agente_real_e_a_trava_chega_ao_painel()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api, gerenciamento: true);
        await agente.EsperarSituacaoAsync(SituacaoAgente.Conectado);
        var (tecnicoId, email) = await api.CriarUsuarioAsync("TECNICO");
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        await (await admin.PutAsJsonAsync($"/api/usuarios/{tecnicoId}/gerenciamento-remoto", new { permitido = true })).EsperarAsync(HttpStatusCode.OK);
        var tecnico = await api.ClienteComoAsync(email);
        var rota = $"/api/dispositivos/{agente.Runtime.DispositivoId}";

        await Esperar.AteAsync(async () =>
        {
            var dispositivo = await (await tecnico.GetAsync(rota)).EsperarAsync(HttpStatusCode.OK);
            return dispositivo.GetProperty("gerenciamentoRemotoHabilitado").GetBoolean();
        }, segundos: 15);

        var processos = await (await tecnico.GetAsync($"{rota}/processos")).EsperarAsync(HttpStatusCode.OK);
        var servicos = await (await tecnico.GetAsync($"{rota}/servicos")).EsperarAsync(HttpStatusCode.OK);
        var processo = Assert.Single(processos.GetProperty("processos").EnumerateArray());
        Assert.Equal("excel.exe", processo.GetProperty("nome").GetString());
        Assert.Equal("EMPRESA\\bia", processo.GetProperty("usuario").GetString());
        Assert.Equal("Spooler", Assert.Single(servicos.GetProperty("servicos").EnumerateArray()).GetProperty("nome").GetString());

        var encerrado = await (await tecnico.PostAsJsonAsync($"{rota}/processos/4321/encerramento", new
        {
            nome = "excel.exe",
            iniciadoEm = processo.GetProperty("iniciadoEm").GetDateTimeOffset(),
            motivo = "Planilha travada"
        })).EsperarAsync(HttpStatusCode.OK);
        var reiniciado = await (await tecnico.PostAsJsonAsync($"{rota}/servicos/Spooler/acoes",
            new { acao = "REINICIAR", motivo = "Fila de impressão parada" })).EsperarAsync(HttpStatusCode.OK);

        Assert.True(encerrado.GetProperty("sucesso").GetBoolean());
        Assert.Equal("\"excel.exe\" (4321) encerrado.", encerrado.GetProperty("mensagem").GetString());
        Assert.Equal("EM_EXECUCAO", reiniciado.GetProperty("estadoServico").GetString());
        Assert.Equal(["encerrar 4321 excel.exe 2026-12-12T09:30:00.0000000+00:00", "REINICIAR_SERVICO Spooler"], agente.Sistema.Acoes);
    }

    [Fact]
    public async Task Agente_real_com_a_trava_bloqueada_recusa_mesmo_se_o_servidor_pedir()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api, gerenciamento: false);
        await agente.EsperarSituacaoAsync(SituacaoAgente.Conectado);

        // O servidor recusa antes (trava informada = bloqueada); aqui o pedido vai direto pelo hub, como se o servidor
        // estivesse comprometido: o agente confere a própria trava e não age.
        var pedidos = api.Services.GetRequiredService<PedidosAgente>();
        var conexoes = api.Services.GetRequiredService<ConexoesAgentes>();
        var hub = api.Services.GetRequiredService<Microsoft.AspNetCore.SignalR.IHubContext<JpHelpDesk.Api.Hubs.AgentesHub>>();
        var dispositivoId = agente.Runtime.DispositivoId!.Value;
        string? conexao = null;
        await Esperar.AteAsync(() => Task.FromResult((conexao = conexoes.UltimaConexao(dispositivoId)) is not null), segundos: 10);
        var pedidoId = pedidos.Abrir<JpHelpDesk.Api.DTOs.Gerenciamento.ResultadoAcaoAgente>(dispositivoId, conexao!);
        var espera = pedidos.EsperarAsync<JpHelpDesk.Api.DTOs.Gerenciamento.ResultadoAcaoAgente>(pedidoId, TimeSpan.FromSeconds(10), CancellationToken.None);

        await Microsoft.AspNetCore.SignalR.ClientProxyExtensions.SendAsync(hub.Clients.Client(conexao!), "ExecutarAcaoGerenciamento",
            new JpHelpDesk.Api.DTOs.Gerenciamento.AcaoGerenciamentoParaAgente(pedidoId, "PARAR_SERVICO", "Spooler", null, null, null));

        var resultado = await espera;
        Assert.False(resultado.Sucesso);
        Assert.Contains("não está liberado", resultado.Mensagem);
        Assert.Empty(agente.Sistema.Acoes);
    }

    [Fact]
    public async Task Arquivos_vao_e_voltam_pelo_agente_real_com_o_sha_conferido_nos_dois_lados()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api, transferencia: true);
        await agente.EsperarSituacaoAsync(SituacaoAgente.Conectado);
        var (tecnicoId, email) = await api.CriarUsuarioAsync("TECNICO");
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        await (await admin.PutAsJsonAsync($"/api/usuarios/{tecnicoId}/transferencia-arquivos", new { permitido = true })).EsperarAsync(HttpStatusCode.OK);
        var tecnico = await api.ClienteComoAsync(email);
        var rota = $"/api/dispositivos/{agente.Runtime.DispositivoId}";

        await Esperar.AteAsync(async () =>
        {
            var dispositivo = await (await tecnico.GetAsync(rota)).EsperarAsync(HttpStatusCode.OK);
            return dispositivo.GetProperty("transferenciaArquivosHabilitado").GetBoolean();
        }, segundos: 15);

        // Envio de 600 KB (3 blocos) e download do mesmo arquivo: o que volta é byte a byte o que foi.
        var conteudo = new byte[600 * 1024];
        Random.Shared.NextBytes(conteudo);
        var corpo = new ByteArrayContent(conteudo);
        corpo.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        var enviado = await (await tecnico.PostAsync($"{rota}/arquivos/envio?pasta=C:%5CTemp&nome=pacote.zip&motivo=Atualizar%20o%20sistema", corpo))
            .EsperarAsync(HttpStatusCode.OK);
        var pasta = await (await tecnico.GetAsync($"{rota}/arquivos?caminho=C:%5CTemp")).EsperarAsync(HttpStatusCode.OK);
        var baixado = await tecnico.PostAsJsonAsync($"{rota}/arquivos/download", new { caminho = @"C:\Temp\pacote.zip", motivo = "Conferir o envio" });

        var sha = Convert.ToHexStringLower(SHA256.HashData(conteudo));
        Assert.Equal(sha, enviado.GetProperty("sha256").GetString());
        Assert.Equal(conteudo, agente.Arquivos.Conteudo(@"C:\Temp\pacote.zip"));
        Assert.Equal("pacote.zip", Assert.Single(pasta.GetProperty("itens").EnumerateArray()).GetProperty("nome").GetString());
        Assert.Equal(HttpStatusCode.OK, baixado.StatusCode);
        Assert.Equal(conteudo, await baixado.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Agente_real_com_a_trava_de_arquivos_bloqueada_recusa_mesmo_se_o_servidor_pedir()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api, transferencia: false);
        await agente.EsperarSituacaoAsync(SituacaoAgente.Conectado);
        agente.Arquivos.Gravar(@"C:\segredo.txt", "não sai"u8.ToArray());

        var hub = api.Services.GetRequiredService<Microsoft.AspNetCore.SignalR.IHubContext<JpHelpDesk.Api.Hubs.AgentesHub>>();
        var pedidos = api.Services.GetRequiredService<PedidosAgente>();
        var conexoes = api.Services.GetRequiredService<ConexoesAgentes>();
        var dispositivoId = agente.Runtime.DispositivoId!.Value;
        var conexao = conexoes.UltimaConexao(dispositivoId);
        var pedidoId = pedidos.Abrir<JpHelpDesk.Api.DTOs.Arquivos.RespostaArquivoAgente>(dispositivoId, conexao!);
        var espera = pedidos.EsperarAsync<JpHelpDesk.Api.DTOs.Arquivos.RespostaArquivoAgente>(pedidoId, TimeSpan.FromSeconds(10), CancellationToken.None);

        await Microsoft.AspNetCore.SignalR.ClientProxyExtensions.SendAsync(hub.Clients.Client(conexao!), "PedidoArquivo",
            new JpHelpDesk.Api.DTOs.Arquivos.PedidoArquivoParaAgente(pedidoId, "ABRIR_LEITURA", @"C:\segredo.txt"));

        var resposta = await espera;
        Assert.Contains("não está liberada", resposta.Erro);
        Assert.Null(resposta.TransferenciaId);
        Assert.Equal(0, agente.Arquivos.Abertos);
    }

    [Fact]
    public async Task Amostras_do_monitoramento_guardadas_offline_chegam_ao_historico_quando_o_agente_conecta()
    {
        // Amostras na fila antes da conexão: o agente mede mesmo sem canal e envia quando conecta.
        await using var agente = await AgenteEmExecucao.IniciarAsync(api);
        var agora = DateTimeOffset.UtcNow;
        agente.Metricas.Enfileirar(new AmostraMetricasAgente(agora.AddMinutes(-2), 12.5, 40, [new VolumeMetricaAgente("C:", 1000, 250)]));
        agente.Metricas.Enfileirar(new AmostraMetricasAgente(agora.AddMinutes(-1), 47.5, 41, [new VolumeMetricaAgente("C:", 1000, 240)]));
        await agente.EsperarSituacaoAsync(SituacaoAgente.Conectado);

        await Esperar.AteAsync(async () => (await agente.ObterMetricasAsync()).GetProperty("pontos").GetArrayLength() == 2);

        var ultima = (await agente.ObterMetricasAsync()).GetProperty("ultima");
        Assert.Equal(47.5, ultima.GetProperty("cpuPercentual").GetDouble());
        Assert.Equal(76, ultima.GetProperty("discoPercentual").GetDouble());
        Assert.Equal("C:", ultima.GetProperty("discoUnidade").GetString());
        Assert.Empty(agente.Metricas.RetirarLote(10)); // a fila esvaziou depois da confirmação
    }

    [Fact]
    public async Task Token_de_instalacao_invalido_deixa_o_agente_aguardando_configuracao()
    {
        await using var agente = await AgenteEmExecucao.IniciarAsync(api, token: "jpa_token-invalido");

        await agente.EsperarSituacaoAsync(SituacaoAgente.ConfiguracaoInvalida);

        Assert.Null(agente.Estado.Atual);
        Assert.Equal("jpa_token-invalido", agente.Configuracao.Atual.TokenRegistro);
    }

    /// <summary>Um agente real rodando em segundo plano durante o teste.</summary>
    private sealed class AgenteEmExecucao : IAsyncDisposable
    {
        private readonly ApiFactory _api;
        private readonly CancellationTokenSource _cancelamento = new();
        private readonly List<SituacaoAgente> _historico = [];
        private Task _execucao = Task.CompletedTask;

        private AgenteEmExecucao(
            ApiFactory api, string token, int heartbeatSegundos, double intervaloInventarioHoras, bool terminal, bool gerenciamento, bool transferencia)
        {
            _api = api;
            Configuracao = new ConfiguracaoFixa(new ConfiguracaoAgente("http://localhost/", token, terminal, GerenciamentoRemoto: gerenciamento,
                TransferenciaArquivos: transferencia));
            Runtime = new AgenteRuntime(
                new OpcoesAgente
                {
                    PermitirHttpLocal = true,
                    IntervaloHeartbeatSegundos = heartbeatSegundos,
                    IntervaloInventarioHoras = intervaloInventarioHoras,
                    AtrasoInicialReconexaoSegundos = 0.1,
                    AtrasoMaximoReconexaoSegundos = 0.5
                },
                Configuracao, Estado, new ProvedorChaveMemoria(), new SistemaFixo(), Coletor,
                new TerminalRemoto(Configuracao, Processo, TimeProvider.System, NullLogger<TerminalRemoto>.Instance),
                new TravaAcessoNaoAssistido(Configuracao), AcessoRemoto,
                new GerenciamentoRemoto(Sistema, new TravaGerenciamentoRemoto(Configuracao), NullLogger<GerenciamentoRemoto>.Instance),
                new TransferenciaArquivos(Arquivos, new TravaTransferenciaArquivos(Configuracao), TimeProvider.System,
                    NullLogger<TransferenciaArquivos>.Instance),
                Logs, Metricas,
                new TransporteTestServer(api), TimeProvider.System, NullLogger<AgenteRuntime>.Instance);
            Runtime.SituacaoAlterada += s => { lock (_historico) { _historico.Add(s); } };
        }

        public AgenteRuntime Runtime { get; }
        public AcessoRemotoRoteirizado AcessoRemoto { get; } = new();
        public ConfiguracaoFixa Configuracao { get; }
        public EstadoMemoria Estado { get; } = new();
        public FilaLogsRemotos Logs { get; } = new();
        public FilaMetricas Metricas { get; } = new();
        public ColetorFixo Coletor { get; } = new();
        public ProcessoFalso Processo { get; } = new();
        public GerenciadorFixo Sistema { get; } = new();
        public ArquivosMemoria Arquivos { get; } = new();

        public static async Task<AgenteEmExecucao> IniciarAsync(
            ApiFactory api, string? token = null, int heartbeatSegundos = 30, double intervaloInventarioHoras = 6, bool terminal = false,
            bool gerenciamento = false, bool transferencia = false)
        {
            var agente = new AgenteEmExecucao(api, token ?? await AgenteDeTeste.CriarTokenRegistroAsync(api), heartbeatSegundos,
                intervaloInventarioHoras, terminal, gerenciamento, transferencia);
            agente._execucao = agente.Runtime.ExecutarAsync(agente._cancelamento.Token);
            return agente;
        }

        /// <summary>Espera o inventário existir no servidor e devolve como a equipe o vê.</summary>
        public async Task<JsonElement> EsperarInventarioAsync()
        {
            var tecnico = await _api.ClienteComoAsync(ApiFactory.Tecnico);
            JsonElement inventario = default;
            await Esperar.AteAsync(async () =>
            {
                var resposta = await tecnico.GetAsync($"/api/dispositivos/{Runtime.DispositivoId}/inventario");
                if (resposta.StatusCode != HttpStatusCode.OK)
                {
                    return false;
                }

                inventario = await resposta.EsperarAsync(HttpStatusCode.OK);
                return true;
            }, segundos: 15);
            return inventario;
        }

        public Task EsperarSituacaoAsync(SituacaoAgente situacao) =>
            Esperar.AteAsync(() => Task.FromResult(Runtime.Situacao == situacao), segundos: 15);

        public async Task<JsonElement> ObterComoEquipeAsync()
        {
            var tecnico = await _api.ClienteComoAsync(ApiFactory.Tecnico);
            return await (await tecnico.GetAsync($"/api/dispositivos/{Runtime.DispositivoId}")).EsperarAsync(HttpStatusCode.OK);
        }

        public async Task<JsonElement> ObterMetricasAsync()
        {
            var tecnico = await _api.ClienteComoAsync(ApiFactory.Tecnico);
            return await tecnico.GetFromJsonAsync<JsonElement>($"/api/dispositivos/{Runtime.DispositivoId}/metricas?periodo=1h");
        }

        public async Task<JsonElement[]> ListarLogsAsync()
        {
            var tecnico = await _api.ClienteComoAsync(ApiFactory.Tecnico);
            var pagina = await tecnico.GetFromJsonAsync<JsonElement>($"/api/dispositivos/{Runtime.DispositivoId}/logs");
            return [.. pagina.GetProperty("itens").EnumerateArray()];
        }

        public async ValueTask DisposeAsync()
        {
            await _cancelamento.CancelAsync();
            await _execucao.WaitAsync(TimeSpan.FromSeconds(15));
            _cancelamento.Dispose();
        }
    }

    private sealed class TransporteTestServer(ApiFactory api) : ITransporteAgente
    {
        public HttpMessageHandler CriarHandler() => api.Server.CreateHandler();

        public void ConfigurarHub(HttpConnectionOptions opcoes)
        {
            opcoes.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
            opcoes.WebSocketFactory = async (contexto, ct) =>
            {
                // Mesmo cabeçalho que o cliente WebSocket real envia (o token vem do desafio-resposta do agente).
                var token = await contexto.Options.AccessTokenProvider!();
                var cliente = api.Server.CreateWebSocketClient();
                cliente.ConfigureRequest = requisicao => requisicao.Headers.Authorization = $"Bearer {token}";
                return await cliente.ConnectAsync(contexto.Uri, ct);
            };
        }
    }

    private sealed class ProvedorChaveMemoria : IProvedorChave
    {
        private ECDsa? _ecdsa;

        public bool Existe() => _ecdsa is not null;

        public IChaveAgente ObterOuCriar() => new Chave(_ecdsa ??= ECDsa.Create(ECCurve.NamedCurves.nistP256));

        public void Excluir() => _ecdsa = null;

        private sealed class Chave(ECDsa ecdsa) : IChaveAgente
        {
            public byte[] ChavePublica => ecdsa.ExportSubjectPublicKeyInfo();

            public byte[] Assinar(byte[] dados) => ecdsa.SignData(dados, HashAlgorithmName.SHA256);

            public void Dispose()
            {
            }
        }
    }

    private sealed class ConfiguracaoFixa(ConfiguracaoAgente inicial) : IFonteConfiguracao
    {
        public ConfiguracaoAgente Atual { get; set; } = inicial;

        public ConfiguracaoAgente Ler() => Atual;

        public void RemoverTokenRegistro() => Atual = Atual with { TokenRegistro = null };
    }

    private sealed class EstadoMemoria : IRepositorioEstado
    {
        public EstadoAgente? Atual { get; private set; }

        public EstadoAgente? Ler() => Atual;

        public void Salvar(EstadoAgente estado) => Atual = estado;

        public void Apagar() => Atual = null;
    }

    /// <summary>
    /// Coletor com dados fixos (o real usa WMI e só existe no Windows; estes testes também rodam no Linux do CI).
    /// </summary>
    private sealed class ColetorFixo : IColetorInventario
    {
        private int _coletas;

        public int Coletas => Volatile.Read(ref _coletas);

        public volatile string Programa = "Visual Studio Code";

        public InventarioAgente Coletar()
        {
            Interlocked.Increment(ref _coletas);
            return new InventarioAgente(
                DateTimeOffset.UtcNow,
                new HardwareInventario("Lenovo", "ThinkPad T14", "PF3ABC12", "AMD Ryzen 7 PRO 5850U", 8, 16, 32L << 30),
                [new SessaoUsuarioInventario(@"EMPRESA\joao", "Console", true)],
                [new DiscoInventario("WDC PC SN730", 512L * 1000 * 1000 * 1000, "SSD", "NVMe")],
                [new VolumeInventario("C:", "Windows", "NTFS", 476L << 30, 120L << 30)],
                [new RedeInventario("Wi-Fi", "Intel(R) Wi-Fi 6 AX200", "AA-BB-CC-00-11-22", ["192.168.1.20"], [], ["192.168.1.1"], 866)],
                [new SoftwareInventario(Programa, "1.96.0", "Microsoft Corporation", new DateOnly(2026, 11, 3), "Usuário", null)]);
        }
    }

    /// <summary>
    /// Processos e serviços falsos (o real usa WTS e o SCM do Windows; estes testes também rodam no Linux do CI).
    /// </summary>
/// <summary>Disco em memória (os testes do backend rodam também no Linux; os arquivos de verdade são testados no agente).</summary>
    private sealed class ArquivosMemoria : IArquivosSistema
    {
        private readonly ConcurrentDictionary<string, byte[]> _arquivos = new(StringComparer.OrdinalIgnoreCase);
        private int _abertos;

        public int Abertos => Volatile.Read(ref _abertos);

        public void Gravar(string caminho, byte[] dados) => _arquivos[caminho] = dados;

        public byte[] Conteudo(string caminho) => _arquivos[caminho];

        public IReadOnlyList<ItemPastaAgente> ListarUnidades() => [new ItemPastaAgente(@"C:\", true, null, null)];

        public PastaLida ListarPasta(string caminho, int maximoItens) => new(caminho,
            [.. _arquivos.Where(a => a.Key.StartsWith(caminho.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                .Select(a => new ItemPastaAgente(a.Key[(a.Key.LastIndexOf('\\') + 1)..], false, a.Value.Length, null))], 0);

        public ArquivoAberto AbrirLeitura(string caminho)
        {
            Interlocked.Increment(ref _abertos);
            return _arquivos.TryGetValue(caminho, out var dados)
                ? new ArquivoAberto(new MemoryStream(dados, writable: false), caminho, dados.Length, null)
                : throw new FileNotFoundException(caminho);
        }

        public ArquivoAberto CriarParcial(string caminhoFinal, long tamanhoBytes)
        {
            Interlocked.Increment(ref _abertos);
            return _arquivos.ContainsKey(caminhoFinal)
                ? throw new ArquivoRecusadoException("Já existe.")
                : new ArquivoAberto(new MemoryStream(), caminhoFinal, tamanhoBytes, caminhoFinal + ".jphd-parcial");
        }

        public string Concluir(ArquivoAberto parcial)
        {
            _arquivos[parcial.Caminho] = ((MemoryStream)parcial.Fluxo).ToArray();
            parcial.Dispose();
            return parcial.Caminho;
        }

        public void Descartar(ArquivoAberto parcial) => parcial.Dispose();
    }

    private sealed class GerenciadorFixo : IGerenciadorSistema
    {
        public ConcurrentQueue<string> Acoes { get; } = new();

        public IReadOnlyList<ProcessoAgente> ListarProcessos(CancellationToken ct) =>
            [new ProcessoAgente(4321, "excel.exe", 2, "EMPRESA\\bia", 150_000_000, 12.5, DateTimeOffset.Parse("2026-12-12T09:30:00Z"))];

        public IReadOnlyList<ServicoAgente> ListarServicos() =>
            [new ServicoAgente("Spooler", "Spooler de Impressão", EstadosServico.EmExecucao, InicializacoesServico.Automatica, true)];

        public ResultadoGerenciamento EncerrarProcesso(int pid, string nome, DateTimeOffset? iniciadoEm)
        {
            Acoes.Enqueue($"encerrar {pid} {nome} {iniciadoEm:O}");
            return new(true, $"\"{nome}\" ({pid}) encerrado.");
        }

        public ResultadoGerenciamento AlterarServico(string nome, string acao)
        {
            Acoes.Enqueue($"{acao} {nome}");
            return new(true, $"\"{nome}\" reiniciado.", EstadosServico.EmExecucao);
        }
    }

    /// <summary>
    /// Processo falso (o executor real usa Job Objects do Windows; estes testes também rodam no Linux do CI).
    /// Escreve "olá" e termina com código 0, ou fica rodando até ser cancelado se <see cref="Demorado"/>.
    /// </summary>
    private sealed class ProcessoFalso : IExecutorProcessos
    {
        public volatile bool Demorado;
        public PedidoProcesso? Ultimo;

        public async Task<int?> ExecutarAsync(PedidoProcesso pedido, Action<FluxoProcesso, string> aoReceber, CancellationToken cancelamento)
        {
            Ultimo = pedido;
            aoReceber(FluxoProcesso.Saida, "olá\r\n");
            if (!Demorado)
            {
                aoReceber(FluxoProcesso.Erro, "aviso\r\n");
                return 0;
            }

            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancelamento);
            }
            catch (OperationCanceledException)
            {
            }

            return null;
        }
    }

    /// <summary>
    /// Acesso remoto do agente sem tela nem WebRTC: segue o roteiro do agente real pelo canal real do runtime
    /// (aguardando aceite → conectando → oferta; resposta → ativa; encerrar → encerrada).
    /// </summary>
    private sealed class AcessoRemotoRoteirizado : IAcessoRemoto
    {
        private ICanalSessoes? _canal;

        public SessaoRemotaAgente? Pedido { get; private set; }
        public IReadOnlyList<SessaoWindowsAgente> SessoesWindows { get; set; } = [];
        public ConcurrentQueue<SinalSessaoRemota> Sinais { get; } = new();

        public IReadOnlyList<SessaoWindowsAgente> Sessoes() => SessoesWindows;
        public ConcurrentQueue<Guid> Encerradas { get; } = new();

        public void Receber(SessaoRemotaAgente sessao, ICanalSessoes canal, CancellationToken conexao)
        {
            (Pedido, _canal) = (sessao, canal);
            _ = Task.Run(async () =>
            {
                await canal.AtualizarAsync(new AtualizacaoSessaoAgente(sessao.SessaoId, StatusSessaoAgente.AguardandoAceite, null, @"EMPRESA\joao"), conexao);
                await canal.AtualizarAsync(new AtualizacaoSessaoAgente(sessao.SessaoId, StatusSessaoAgente.Conectando, null, @"EMPRESA\joao"), conexao);
                await canal.EnviarSinalAsync(new SinalSessaoRemota(sessao.SessaoId, TiposSinal.Oferta, "v=0 oferta-do-agente", null, null, null), conexao);
            }, CancellationToken.None);
        }

        public void ReceberSinal(SinalSessaoRemota sinal)
        {
            Sinais.Enqueue(sinal);
            if (sinal.Tipo == TiposSinal.Resposta)
            {
                _ = _canal!.AtualizarAsync(new AtualizacaoSessaoAgente(sinal.SessaoId, StatusSessaoAgente.Ativa, null, null), CancellationToken.None);
            }
        }

        public void Encerrar(Guid sessaoId)
        {
            Encerradas.Enqueue(sessaoId);
            _ = _canal!.AtualizarAsync(new AtualizacaoSessaoAgente(sessaoId, StatusSessaoAgente.Encerrada, "Encerrada pelo técnico.", null), CancellationToken.None);
        }

        public Task AguardarAsync() => Task.CompletedTask;
    }

    private sealed class SistemaFixo : IInformacoesSistema
    {
        public IdentificacaoAgente Obter() =>
            new("PC-AGENTE-REAL", "empresa.local", "Microsoft Windows Server 2019 Standard", "10.0.17763.1", "Server", "X64", "1.0.0");
    }
}

internal static class Esperar
{
    public static async Task AteAsync(Func<Task<bool>> condicao, int segundos = 10)
    {
        var limite = DateTime.UtcNow.AddSeconds(segundos);
        while (DateTime.UtcNow < limite)
        {
            if (await condicao())
            {
                return;
            }

            await Task.Delay(100);
        }

        Assert.Fail($"A condição não foi atendida em {segundos} segundos.");
    }
}
