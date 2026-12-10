using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace HelpDesk.Agent.SessionHelper.Ipc;

/// <summary>Processo conectado ao pipe não é o helper que o serviço abriu.</summary>
public sealed class ClienteNaoAutorizadoException(string mensagem) : Exception(mensagem);

/// <summary>
/// Named Pipe entre o serviço e o helper.
/// <list type="bullet">
/// <item><b>Nome aleatório</b> por sessão (<c>JpHelpDesk.Helper.&lt;32 hex&gt;</c>), passado ao helper na linha de comando.</item>
/// <item><b><see cref="PipeOptions.CurrentUserOnly"/></b>: o Windows cria o pipe com ACL só para o usuário do serviço
/// (SYSTEM em produção) e o cliente confere que o dono do pipe é o mesmo usuário — nenhum dos dois lados
/// aceita um impostor de outra conta.</item>
/// <item><b>PID do cliente</b> conferido com o processo que o serviço criou (<c>GetNamedPipeClientProcessId</c>).</item>
/// <item>Uma conexão só (<c>maxNumberOfServerInstances: 1</c>).</item>
/// </list>
/// </summary>
public static partial class PipeHelper
{
    public const string Prefixo = "JpHelpDesk.Helper.";

    public static string NovoNome() => Prefixo + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    /// <summary>Nome aceito pelo helper (evita que a linha de comando aponte para um pipe qualquer).</summary>
    public static bool NomeValido(string? nome) =>
        nome is not null && nome.Length == Prefixo.Length + 32 && nome.StartsWith(Prefixo, StringComparison.Ordinal)
        && nome[Prefixo.Length..].All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>Buffer de cada sentido: sem ele (tamanho 0), toda escrita espera o outro lado ler.</summary>
    public const int TamanhoBuffer = 1024 * 1024;

    /// <summary>Lado do serviço: cria o pipe (antes de abrir o helper, para que ele já exista quando o helper subir).</summary>
    public static NamedPipeServerStream CriarServidor(string nome) =>
        new(nome, PipeDirection.InOut, maxNumberOfServerInstances: 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance, TamanhoBuffer, TamanhoBuffer);

    /// <summary>Lado do serviço: espera o helper conectar e confere o PID dele.</summary>
    public static async Task<CanalMensagens> AguardarHelperAsync(NamedPipeServerStream servidor, int? pidEsperado, TimeSpan limite, CancellationToken ct)
    {
        using var tempo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        tempo.CancelAfter(limite);
        try
        {
            await servidor.WaitForConnectionAsync(tempo.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"O helper não conectou ao pipe em {limite.TotalSeconds} s.");
        }

        if (pidEsperado is { } pid)
        {
            var pidCliente = PidDoCliente(servidor.SafePipeHandle);
            if (pidCliente != pid)
            {
                servidor.Disconnect();
                throw new ClienteNaoAutorizadoException($"Processo {pidCliente} conectou ao pipe do helper; esperado {pid}.");
            }
        }

        return new CanalMensagens(servidor);
    }

    /// <summary>Lado do helper: conecta ao pipe do serviço.</summary>
    public static async Task<CanalMensagens> ConectarAsync(string nome, TimeSpan limite, CancellationToken ct)
    {
        if (!NomeValido(nome))
        {
            throw new ArgumentException("Nome de pipe inválido.", nameof(nome));
        }

        var cliente = new NamedPipeClientStream(".", nome, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await cliente.ConnectAsync((int)limite.TotalMilliseconds, ct);
            return new CanalMensagens(cliente);
        }
        catch
        {
            await cliente.DisposeAsync();
            throw;
        }
    }

    internal static int PidDoCliente(SafePipeHandle pipe)
    {
        if (!GetNamedPipeClientProcessId(pipe, out var pid))
        {
            throw new IOException("Não foi possível identificar o processo conectado ao pipe.", Marshal.GetLastPInvokeError());
        }
        return (int)pid;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientProcessId);
}
