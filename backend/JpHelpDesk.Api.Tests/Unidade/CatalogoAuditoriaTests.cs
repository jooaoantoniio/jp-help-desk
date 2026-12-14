using System.Reflection;
using JpHelpDesk.Api.DTOs.Dispositivos;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Services.Agentes;

namespace JpHelpDesk.Api.Tests.Unidade;

/// <summary>Fase 5e: rótulos das ações, células do CSV e fuso da exportação.</summary>
public class CatalogoAuditoriaTests
{
    [Fact]
    public void Toda_acao_registrada_tem_rotulo_e_grupo_no_catalogo()
    {
        var constantes = typeof(AcoesAuditoria)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral)
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();

        Assert.Equal(constantes.Order(), CatalogoAuditoria.Acoes.Select(a => a.Codigo).Order());
        Assert.All(CatalogoAuditoria.Acoes, a =>
        {
            Assert.False(string.IsNullOrWhiteSpace(a.Rotulo));
            Assert.Contains(a.Grupo, CatalogoAuditoria.Grupos);
        });
    }

    [Fact]
    public void Acao_fora_do_catalogo_aparece_pelo_codigo()
    {
        Assert.Equal("Computador revogado", CatalogoAuditoria.Rotulo(AcoesAuditoria.DispositivoRevogado));
        Assert.Equal("ACAO_ANTIGA", CatalogoAuditoria.Rotulo("ACAO_ANTIGA"));
    }

    [Theory]
    [InlineData("texto comum", "\"texto comum\"")]
    [InlineData("", "\"\"")]
    [InlineData("a;b", "\"a;b\"")]
    [InlineData("disse \"oi\"", "\"disse \"\"oi\"\"\"")]
    [InlineData("=1+1", "\"'=1+1\"")]
    [InlineData("+55 11", "\"'+55 11\"")]
    [InlineData("-cmd|' /C calc'!A0", "\"'-cmd|' /C calc'!A0\"")]
    [InlineData("@SUM(A1)", "\"'@SUM(A1)\"")]
    [InlineData("\t=1", "\"'\t=1\"")]
    [InlineData("linha 1\r\nlinha 2", "\"linha 1\r\nlinha 2\"")]
    [InlineData("a=1", "\"a=1\"")]
    public void Celula_entre_aspas_e_sem_formula(string valor, string esperado)
    {
        Assert.Equal(esperado, CsvAuditoria.Celula(valor));
    }

    [Fact]
    public void Fuso_desconhecido_ou_ausente_vira_utc()
    {
        Assert.Equal("America/Sao_Paulo", ConsultaAuditoriaService.Fuso("America/Sao_Paulo").Id);
        Assert.Same(TimeZoneInfo.Utc, ConsultaAuditoriaService.Fuso(null));
        Assert.Same(TimeZoneInfo.Utc, ConsultaAuditoriaService.Fuso("Marte/Olympus"));
        Assert.Same(TimeZoneInfo.Utc, ConsultaAuditoriaService.Fuso(new string('A', 65)));
    }

    [Fact]
    public void Filtros_descritos_para_a_auditoria_da_exportacao()
    {
        Assert.Equal("nenhum", ConsultaAuditoriaService.DescreverFiltros(new AuditoriaQuery()));
        Assert.Equal("usuário #3, grupo \"Alertas\", texto \"cpu\"",
            ConsultaAuditoriaService.DescreverFiltros(new AuditoriaQuery { UsuarioId = 3, Grupo = "Alertas", Texto = " cpu " }));
    }
}
