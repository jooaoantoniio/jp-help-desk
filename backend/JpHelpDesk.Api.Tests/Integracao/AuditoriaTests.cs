using System.Net;
using System.Text;
using System.Text.Json;
using JpHelpDesk.Api.Data;
using JpHelpDesk.Api.DTOs.Dispositivos;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace JpHelpDesk.Api.Tests.Integracao;

/// <summary>
/// Remote Management, Fase 5 (parte 5e): tela de auditoria com filtros e exportação CSV. O banco de testes é
/// compartilhado e a auditoria só cresce, então cada teste grava os próprios eventos com uma marca única nos
/// detalhes e filtra por ela.
/// </summary>
public class AuditoriaTests(ApiFactory api)
{
    private static readonly DateTimeOffset Base = new(2026, 1, 10, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Filtros_combinam_e_cada_evento_traz_rotulo_pessoa_e_computador()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var apagado = Guid.NewGuid();
        var marca = Marca();
        var adminId = await IdDoUsuarioAsync(ApiFactory.Admin);
        await GravarAsync(
            Evento(AcoesAuditoria.ServicoParado, $"{marca} parou o Spooler", adminId, agente.DispositivoId, Base),
            Evento(AcoesAuditoria.ComandoSolicitado, $"{marca} Get-Process", adminId, agente.DispositivoId, Base.AddHours(1)),
            Evento(AcoesAuditoria.AlertaAberto, $"{marca} alerta de CPU", null, apagado, Base.AddHours(2)),
            Evento(AcoesAuditoria.ArquivoBaixado, $"{marca} C:\\log.txt", adminId, null, Base.AddDays(3)));
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);

        // Sem outro filtro: os 4, mais recentes primeiro.
        var todos = Itens(await ListarAsync(admin, $"texto={marca}"));
        Assert.Equal([AcoesAuditoria.ArquivoBaixado, AcoesAuditoria.AlertaAberto, AcoesAuditoria.ComandoSolicitado, AcoesAuditoria.ServicoParado],
            todos.Select(e => e.GetProperty("acao").GetString()));

        var parado = todos[3];
        Assert.Equal("Serviço parado", parado.GetProperty("acaoDescricao").GetString());
        Assert.Equal("Administrador", parado.GetProperty("usuario").GetProperty("nome").GetString());
        Assert.Equal(agente.Hostname, parado.GetProperty("hostname").GetString());

        var alerta = todos[1];
        Assert.Equal(JsonValueKind.Null, alerta.GetProperty("usuario").ValueKind);
        Assert.Equal(apagado, alerta.GetProperty("dispositivoId").GetGuid());
        Assert.Equal(JsonValueKind.Null, alerta.GetProperty("hostname").ValueKind); // registro apagado: só o Id

        Assert.Equal([AcoesAuditoria.ComandoSolicitado], Acoes(await ListarAsync(admin, $"texto={marca}&acao=COMANDO_SOLICITADO")));
        Assert.Equal([AcoesAuditoria.ServicoParado],
            Acoes(await ListarAsync(admin, $"texto={marca}&grupo={Uri.EscapeDataString(CatalogoAuditoria.GrupoGerenciamento)}")));
        Assert.Equal([AcoesAuditoria.ComandoSolicitado, AcoesAuditoria.ServicoParado],
            Acoes(await ListarAsync(admin, $"texto={marca}&dispositivoId={agente.DispositivoId}")));
        Assert.Equal([AcoesAuditoria.AlertaAberto], Acoes(await ListarAsync(admin, $"texto={marca}&semUsuario=true")));
        Assert.Equal(3, Itens(await ListarAsync(admin, $"texto={marca}&usuarioId={adminId}")).Count);

        // Período fechado nas duas pontas (limites incluídos).
        var de = Uri.EscapeDataString(Base.AddHours(1).ToString("O"));
        var ate = Uri.EscapeDataString(Base.AddHours(2).ToString("O"));
        Assert.Equal([AcoesAuditoria.AlertaAberto, AcoesAuditoria.ComandoSolicitado],
            Acoes(await ListarAsync(admin, $"texto={marca}&de={de}&ate={ate}")));

        // Texto é procurado literalmente: % e _ não são curingas.
        Assert.Empty(Itens(await ListarAsync(admin, $"texto={marca}%25Spooler")));
        Assert.Single(Itens(await ListarAsync(admin, $"texto={Uri.EscapeDataString(marca + " parou")}")));

        // Paginação estável.
        var pagina = await ListarAsync(admin, $"texto={marca}&pagina=2&tamanhoPagina=3");
        Assert.Equal(4, pagina.GetProperty("totalItens").GetInt32());
        Assert.Equal([AcoesAuditoria.ServicoParado], Acoes(pagina));
    }

    [Theory]
    [InlineData("de=2026-02-01T00:00:00Z&ate=2026-01-01T00:00:00Z", "de")]
    [InlineData("acao=NAO_EXISTE", "acao")]
    [InlineData("grupo=Nenhum", "grupo")]
    [InlineData("usuarioId=1&semUsuario=true", "usuarioId")]
    [InlineData("tamanhoPagina=51", "tamanhoPagina")]
    public async Task Filtro_invalido_responde_400(string filtro, string campo)
    {
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);

        var problema = await (await admin.GetAsync($"/api/dispositivos/auditoria?{filtro}")).EsperarAsync(HttpStatusCode.BadRequest);
        Assert.NotEmpty(problema.ErrosDoCampo(campo));
        await (await admin.GetAsync($"/api/dispositivos/auditoria/exportacao?{filtro}")).EsperarAsync(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Texto_longo_demais_responde_400()
    {
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);

        var problema = await (await admin.GetAsync($"/api/dispositivos/auditoria?texto={new string('a', 201)}"))
            .EsperarAsync(HttpStatusCode.BadRequest);
        Assert.NotEmpty(problema.ErrosDoCampo("texto"));
    }

    [Theory]
    [InlineData(ApiFactory.Tecnico)]
    [InlineData(ApiFactory.Usuario)]
    public async Task So_o_admin_consulta_e_exporta(string email)
    {
        var cliente = await api.ClienteComoAsync(email);

        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetAsync("/api/dispositivos/auditoria")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetAsync("/api/dispositivos/auditoria/opcoes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetAsync("/api/dispositivos/auditoria/exportacao")).StatusCode);
    }

    [Fact]
    public async Task Opcoes_trazem_o_catalogo_e_quem_aparece_na_auditoria()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var apagado = Guid.NewGuid();
        var (inativoId, _) = await api.CriarUsuarioAsync("TECNICO");
        await GravarAsync(
            Evento(AcoesAuditoria.ComandoSolicitado, Marca(), inativoId, apagado, Base),
            Evento(AcoesAuditoria.ComandoSolicitado, Marca(), null, agente.DispositivoId, Base));
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/usuarios/{inativoId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/dispositivos/{agente.DispositivoId}")).StatusCode);

        var opcoes = await (await admin.GetAsync("/api/dispositivos/auditoria/opcoes")).EsperarAsync(HttpStatusCode.OK);

        Assert.Equal(CatalogoAuditoria.Acoes.Count, opcoes.GetProperty("acoes").GetArrayLength());
        Assert.Equal(CatalogoAuditoria.Grupos, opcoes.GetProperty("grupos").EnumerateArray().Select(g => g.GetString()!));
        var parado = opcoes.GetProperty("acoes").EnumerateArray().Single(a => a.GetProperty("codigo").GetString() == "SERVICO_PARADO");
        Assert.Equal("Serviço parado", parado.GetProperty("rotulo").GetString());
        Assert.Equal(CatalogoAuditoria.GrupoGerenciamento, parado.GetProperty("grupo").GetString());

        // Quem foi desativado continua respondendo pelo que fez.
        Assert.Contains(opcoes.GetProperty("usuarios").EnumerateArray(), u => u.GetProperty("id").GetInt32() == inativoId);

        var dispositivos = opcoes.GetProperty("dispositivos").EnumerateArray().ToList();
        var revogado = dispositivos.Single(d => d.GetProperty("id").GetGuid() == agente.DispositivoId);
        Assert.Equal(agente.Hostname, revogado.GetProperty("hostname").GetString());
        Assert.False(revogado.GetProperty("ativo").GetBoolean());
        var semRegistro = dispositivos.Single(d => d.GetProperty("id").GetGuid() == apagado);
        Assert.Equal(JsonValueKind.Null, semRegistro.GetProperty("hostname").ValueKind);
    }

    [Fact]
    public async Task Exportacao_gera_csv_para_o_excel_protegido_contra_formulas_e_fica_na_auditoria()
    {
        await using var agente = await new AgenteDeTeste(api).RegistrarComTokenNovoAsync();
        var marca = Marca();
        var adminId = await IdDoUsuarioAsync(ApiFactory.Admin);
        await GravarAsync(
            Evento(AcoesAuditoria.ComandoSolicitado, $"=HYPERLINK(\"http://x\";\"{marca}\")", adminId, agente.DispositivoId, Base),
            Evento(AcoesAuditoria.AlertaResolvido, $"{marca} resolvido; \"ok\"\nfim", null, Guid.NewGuid(), Base.AddMinutes(1)));
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);

        var resposta = await admin.GetAsync($"/api/dispositivos/auditoria/exportacao?texto={marca}&fuso=America/Sao_Paulo");

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal("text/csv", resposta.Content.Headers.ContentType!.MediaType);
        Assert.Matches(@"^auditoria-\d{8}-\d{4}\.csv$", resposta.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        Assert.Equal("2", resposta.Headers.GetValues("X-Total-Eventos").Single());

        var bytes = await resposta.Content.ReadAsByteArrayAsync();
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]);
        var csv = Encoding.UTF8.GetString(bytes[3..]);
        var linhas = csv.Split("\r\n");
        Assert.Equal(
            "\"Data/hora (America/Sao_Paulo)\";\"Ação\";\"Código da ação\";\"Usuário\";\"Computador\";\"Id do computador\";\"Detalhes\";\"IP\"",
            linhas[0]);

        // Mais recente primeiro; aspas dobradas; a quebra de linha fica dentro da célula entre aspas.
        Assert.StartsWith($"\"10/01/2026 12:01:00\";\"Alerta resolvido\";\"ALERTA_RESOLVIDO\";\"(agente ou sistema)\";\"(registro apagado)\";", linhas[1]);
        Assert.Contains($"\"{marca} resolvido; \"\"ok\"\"\nfim\"", csv);

        // A fórmula vira texto: o apóstrofo na frente impede o Excel de executá-la.
        Assert.StartsWith($"\"10/01/2026 12:00:00\";\"Comando executado\";\"COMANDO_SOLICITADO\";\"Administrador\";\"{agente.Hostname}\";\"{agente.DispositivoId}\";\"'=HYPERLINK(",
            linhas[^2]);
        Assert.Equal(string.Empty, linhas[^1]);

        var exportacao = Itens(await ListarAsync(admin, $"acao=AUDITORIA_EXPORTADA&texto={marca}")).Single();
        Assert.Equal(adminId, exportacao.GetProperty("usuario").GetProperty("id").GetInt32());
        Assert.Contains("exportou 2 de 2 eventos", exportacao.GetProperty("detalhes").GetString());
        Assert.Contains($"texto \"{marca}\"", exportacao.GetProperty("detalhes").GetString());
    }

    [Fact]
    public async Task Exportacao_sem_fuso_conhecido_usa_utc()
    {
        var marca = Marca();
        await GravarAsync(Evento(AcoesAuditoria.InventarioSolicitado, marca, null, null, Base));
        var admin = await api.ClienteComoAsync(ApiFactory.Admin);

        var csv = await (await admin.GetAsync($"/api/dispositivos/auditoria/exportacao?texto={marca}&fuso=Marte/Olympus"))
            .Content.ReadAsStringAsync();

        Assert.Contains("\"Data/hora (UTC)\"", csv);
        Assert.Contains("\"10/01/2026 15:00:00\";\"Inventário solicitado\"", csv);
    }

    [Fact]
    public async Task Exportacao_leva_so_os_mais_recentes_ate_o_limite_e_informa_o_total()
    {
        var marca = Marca();
        await GravarAsync(Enumerable.Range(0, 5)
            .Select(i => Evento(AcoesAuditoria.InventarioSolicitado, $"{marca} {i}", null, null, Base.AddMinutes(i))).ToArray());

        using var escopo = api.Services.CreateScope();
        var repositorio = escopo.ServiceProvider.GetRequiredService<IAuditoriaRepository>();
        var (total, linhas) = await repositorio.ListarParaExportarAsync(new AuditoriaQuery { Texto = marca }, 3, CancellationToken.None);

        Assert.Equal(5, total);
        Assert.Equal([$"{marca} 4", $"{marca} 3", $"{marca} 2"], linhas.Select(l => l.Detalhes));
    }

    // ---------- Apoio ----------

    private static string Marca() => $"aud-{Guid.NewGuid():N}"[..16];

    private static EventoAuditoria Evento(string acao, string detalhes, int? usuarioId, Guid? dispositivoId, DateTimeOffset quando) =>
        new() { Acao = acao, Detalhes = detalhes, UsuarioId = usuarioId, DispositivoId = dispositivoId, Ip = "10.0.0.1", OcorridoEm = quando };

    private async Task GravarAsync(params EventoAuditoria[] eventos)
    {
        using var escopo = api.Services.CreateScope();
        var banco = escopo.ServiceProvider.GetRequiredService<AppDbContext>();
        banco.EventosAuditoria.AddRange(eventos);
        await banco.SaveChangesAsync();
    }

    private async Task<int> IdDoUsuarioAsync(string email)
    {
        using var escopo = api.Services.CreateScope();
        return await escopo.ServiceProvider.GetRequiredService<AppDbContext>().Usuarios.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
    }

    private static async Task<JsonElement> ListarAsync(HttpClient cliente, string filtro) =>
        await (await cliente.GetAsync($"/api/dispositivos/auditoria?{filtro}&tamanhoPagina=50")).EsperarAsync(HttpStatusCode.OK);

    private static List<JsonElement> Itens(JsonElement pagina) => pagina.GetProperty("itens").EnumerateArray().ToList();

    private static IEnumerable<string?> Acoes(JsonElement pagina) => Itens(pagina).Select(e => e.GetProperty("acao").GetString());
}
