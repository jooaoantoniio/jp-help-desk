using HelpDesk.Agent.SessionHelper;
using HelpDesk.Agent.SessionHelper.Ipc;

namespace HelpDesk.Agent.Service.Instalacao;

/// <summary>
/// <c>JpHelpDesk.Agent.exe sessao-helper &lt;pipe&gt;</c>: o processo auxiliar do acesso remoto. Só o serviço o abre,
/// na sessão do usuário escolhida, com o nome de um pipe que ele acabou de criar. O pipe só aceita a mesma conta
/// do serviço (<see cref="PipeHelper"/>), então rodar este comando à mão, como outro usuário, não conecta a nada.
/// </summary>
public static class ComandoSessaoHelper
{
    public const string Comando = "sessao-helper";
    public static readonly TimeSpan EsperaConexao = TimeSpan.FromSeconds(10);

    /// <summary>0: encerrou normalmente; 1: uso errado ou pipe indisponível; 2/3: ver <see cref="HelperSessao"/>.</summary>
    public static async Task<int> ExecutarAsync(string[] args)
    {
        if (args.Length != 2 || !PipeHelper.NomeValido(args[1]))
        {
            Console.Error.WriteLine("Uso interno do serviço: JpHelpDesk.Agent.exe sessao-helper <pipe>");
            return 1;
        }

        using var encerrar = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            encerrar.Cancel();
        };

        try
        {
            await using var canal = await PipeHelper.ConectarAsync(args[1], EsperaConexao, encerrar.Token);
            return await new HelperSessao(canal, RecursosHelper.DoWindows()).ExecutarAsync(encerrar.Token);
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Não foi possível falar com o serviço: " + e.Message);
            return 1;
        }
    }
}
