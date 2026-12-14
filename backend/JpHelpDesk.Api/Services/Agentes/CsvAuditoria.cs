using System.Globalization;
using System.Text;
using JpHelpDesk.Api.DTOs.Dispositivos;
using JpHelpDesk.Api.Models;

namespace JpHelpDesk.Api.Services.Agentes;

/// <summary>
/// CSV da auditoria no formato que o Excel em português abre com dois cliques: UTF-8 com BOM, separador ";" e
/// quebra de linha CRLF.
/// </summary>
public static class CsvAuditoria
{
    private const char Separador = ';';

    public static byte[] Gerar(IEnumerable<LinhaAuditoria> linhas, TimeZoneInfo fuso)
    {
        var csv = new StringBuilder();
        Linha(csv, [$"Data/hora ({fuso.Id})", "Ação", "Código da ação", "Usuário", "Computador", "Id do computador", "Detalhes", "IP"]);

        foreach (var l in linhas)
        {
            Linha(csv,
            [
                TimeZoneInfo.ConvertTime(l.OcorridoEm, fuso).ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture),
                CatalogoAuditoria.Rotulo(l.Acao),
                l.Acao,
                l.UsuarioId is null ? "(agente ou sistema)" : l.UsuarioNome ?? string.Empty,
                l.DispositivoId is null ? string.Empty : l.Hostname ?? "(registro apagado)",
                l.DispositivoId?.ToString() ?? string.Empty,
                l.Detalhes,
                l.Ip ?? string.Empty,
            ]);
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())];
    }

    /// <summary>
    /// Uma célula pronta para o CSV. Os detalhes trazem texto digitado por pessoas (comandos, motivos, caminhos):
    /// uma célula que começa com = + - @ ou tabulação seria executada como fórmula pelo Excel ("CSV injection"),
    /// então ela ganha um apóstrofo na frente, que faz o Excel tratá-la como texto. Toda célula vai entre aspas
    /// (aspas internas dobradas), o que protege o ";" e as quebras de linha.
    /// </summary>
    public static string Celula(string valor)
    {
        if (valor.Length > 0 && valor[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n')
        {
            valor = "'" + valor;
        }

        return "\"" + valor.Replace("\"", "\"\"") + "\"";
    }

    private static void Linha(StringBuilder csv, string[] celulas)
    {
        csv.AppendJoin(Separador, celulas.Select(Celula));
        csv.Append("\r\n");
    }
}
