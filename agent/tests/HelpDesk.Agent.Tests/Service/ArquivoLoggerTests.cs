using HelpDesk.Agent.Service.Logging;
using Microsoft.Extensions.Logging;

namespace HelpDesk.Agent.Tests.Service;

public sealed class ArquivoLoggerTests : IDisposable
{
    private readonly string _pasta = Directory.CreateTempSubdirectory("jpagent-logs-").FullName;

    [Fact]
    public void Grava_linha_com_horario_nivel_categoria_e_excecao_no_arquivo_do_dia()
    {
        var relogio = new RelogioAjustavel(new DateTimeOffset(2026, 12, 9, 10, 30, 0, TimeSpan.Zero));
        using (var provedor = new ArquivoLoggerProvider(_pasta, relogio))
        {
            var logger = provedor.CreateLogger("Teste.Categoria");
            logger.LogDebug("não grava (abaixo do mínimo)");
            logger.LogWarning("Conexão perdida");
            logger.LogError(new InvalidOperationException("falhou"), "Erro com exceção");
        }

        // Reinício do serviço no mesmo dia: continua o arquivo existente.
        using (var provedor = new ArquivoLoggerProvider(_pasta, relogio))
        {
            provedor.CreateLogger("Teste.Categoria").LogWarning("Segunda sessão");
        }

        var arquivo = Path.Combine(_pasta, "agent-20261209.log");
        var texto = File.ReadAllText(arquivo);
        var bytes = File.ReadAllBytes(arquivo);
        byte[] bom = [0xEF, 0xBB, 0xBF];
        Assert.Equal(bom, bytes[..3]); // BOM UTF-8 no início...
        Assert.Equal(-1, bytes.AsSpan(3).IndexOf(bom)); // ...e só lá (reabrir o arquivo não repete)
        Assert.Contains("2026-12-09T10:30:00.000Z [WRN] Teste.Categoria: Conexão perdida", texto);
        Assert.Contains("[ERR] Teste.Categoria: Erro com exceção", texto);
        Assert.Contains("System.InvalidOperationException: falhou", texto);
        Assert.Contains("Segunda sessão", texto);
        Assert.DoesNotContain("não grava", texto);
    }

    [Fact]
    public void Virada_do_dia_cria_arquivo_novo_e_apaga_os_com_mais_de_14_dias()
    {
        var antigo = Path.Combine(_pasta, "agent-20261101.log");
        File.WriteAllText(antigo, "velho");
        File.SetLastWriteTimeUtc(antigo, new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));
        var recente = Path.Combine(_pasta, "agent-20261205.log");
        File.WriteAllText(recente, "recente");
        File.SetLastWriteTimeUtc(recente, new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc));

        var relogio = new RelogioAjustavel(new DateTimeOffset(2026, 12, 9, 23, 59, 0, TimeSpan.Zero));
        using (var provedor = new ArquivoLoggerProvider(_pasta, relogio))
        {
            var logger = provedor.CreateLogger("t");
            logger.LogInformation("dia 9");
            relogio.Agora = relogio.Agora.AddMinutes(2);
            logger.LogInformation("dia 10");
        }

        Assert.False(File.Exists(antigo));
        Assert.True(File.Exists(recente));
        Assert.Contains("dia 9", File.ReadAllText(Path.Combine(_pasta, "agent-20261209.log")));
        Assert.Contains("dia 10", File.ReadAllText(Path.Combine(_pasta, "agent-20261210.log")));
    }

    public void Dispose() => Directory.Delete(_pasta, recursive: true);

    private sealed class RelogioAjustavel(DateTimeOffset agora) : TimeProvider
    {
        public DateTimeOffset Agora { get; set; } = agora;

        public override DateTimeOffset GetUtcNow() => Agora;
    }
}
