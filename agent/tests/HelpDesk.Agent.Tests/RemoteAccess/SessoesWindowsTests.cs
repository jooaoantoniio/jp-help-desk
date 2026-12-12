using System.Diagnostics;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.RemoteAccess;

namespace HelpDesk.Agent.Tests.RemoteAccess;

/// <summary>Lista de sessões do Windows de verdade (WTSEnumerateSessions), como o agente informa ao servidor (4c).</summary>
public class SessoesWindowsTests
{
    [Fact]
    public void Lista_a_sessao_deste_processo_com_o_usuario_e_o_console_primeiro()
    {
        var atual = Process.GetCurrentProcess().SessionId;
        Assert.SkipWhen(atual == 0, "Sessão 0 (serviço) não tem usuário nem tela.");

        var sessoes = new AmbienteSessaoWindows().Sessoes();

        var esta = Assert.Single(sessoes, s => s.Id == atual);
        Assert.Equal($@"{Environment.UserDomainName}\{Environment.UserName}", esta.Usuario, ignoreCase: true);
        Assert.Equal(EstadosSessaoWindows.Ativa, esta.Estado);
        Assert.DoesNotContain(sessoes, s => s.Id == 0);
        Assert.True(sessoes.Count <= 1 || sessoes[0].Tipo == TiposSessaoWindows.Console || sessoes.All(s => s.Tipo == TiposSessaoWindows.Rdp));
        Assert.Equal(sessoes.Count, sessoes.Select(s => s.Id).Distinct().Count());
    }
}
