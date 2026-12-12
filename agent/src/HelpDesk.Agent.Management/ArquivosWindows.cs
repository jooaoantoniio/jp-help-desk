using System.Runtime.InteropServices;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Sistema;
using Microsoft.Win32.SafeHandles;

namespace HelpDesk.Agent.Management;

/// <summary>
/// Arquivos do Windows para a transferência (Fase 5, parte 5b — ADR-020). O serviço roda como SYSTEM, então as regras
/// daqui são a proteção que sobra depois da permissão e da trava:
/// <list type="bullet">
/// <item>Só caminhos completos de unidades locais (<c>C:\...</c>). Rede (<c>\\servidor</c>), dispositivos (<c>\\.\</c>,
/// <c>\\?\</c>), fluxos alternativos (<c>arquivo:fluxo</c>), curingas, <c>.</c> e <c>..</c> são recusados.</item>
/// <item>O caminho conferido é o de verdade, lido do identificador já aberto (<c>GetFinalPathNameByHandle</c>): um atalho
/// de pasta (junção, link simbólico) não leva a uma pasta protegida.</item>
/// <item>Pastas protegidas (nem ler, nem gravar): dados do agente, registro do Windows (<c>System32\config</c>), chaves
/// de máquina (<c>ProgramData\Microsoft\Crypto</c>) e chaves mestras do DPAPI (<c>System32\Microsoft\Protect</c>).</item>
/// <item>Sem gravação: a pasta do Windows e a pasta de instalação do agente.</item>
/// <item>Gravação só de arquivo novo (nunca sobrescreve), primeiro num arquivo parcial na mesma pasta.</item>
/// </list>
/// </summary>
public sealed partial class ArquivosWindows : IArquivosSistema
{
    /// <summary>Sufixo dos arquivos parciais (um arquivo que sobrar com esse nome é de uma cópia interrompida).</summary>
    public const string SufixoParcial = ".jphd-parcial";

    private static readonly HashSet<string> NomesReservados = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³"
    };

    private readonly string[] _protegidas;
    private readonly string[] _semGravacao;

    /// <param name="protegidas">Pastas que o agente nunca lê nem grava.</param>
    /// <param name="semGravacao">Pastas em que o agente não grava.</param>
    public ArquivosWindows(IEnumerable<string> protegidas, IEnumerable<string> semGravacao)
    {
        _protegidas = [.. protegidas.SelectMany(FormasDoCaminho).Distinct(StringComparer.OrdinalIgnoreCase)];
        _semGravacao = [.. semGravacao.SelectMany(FormasDoCaminho).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>As regras do serviço instalado.</summary>
    /// <param name="diretorioDados">Pasta de dados do agente (agent.json, estado, logs).</param>
    public static ArquivosWindows ParaOServico(string diretorioDados)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        return new ArquivosWindows(
            [
                diretorioDados,
                Path.Join(windows, "System32", "config"),
                Path.Join(programData, "Microsoft", "Crypto"),
                Path.Join(windows, "System32", "Microsoft", "Protect")
            ],
            [windows, AppContext.BaseDirectory]);
    }

    public IReadOnlyList<ItemPastaAgente> ListarUnidades()
    {
        var unidades = new List<ItemPastaAgente>();
        foreach (var unidade in DriveInfo.GetDrives())
        {
            try
            {
                if (unidade.DriveType is DriveType.Fixed or DriveType.Removable or DriveType.CDRom && unidade.IsReady)
                {
                    unidades.Add(new ItemPastaAgente(unidade.Name, true, null, null));
                }
            }
            catch (IOException)
            {
                // Unidade que some durante a consulta (pen drive retirado): fica de fora.
            }
        }

        return unidades;
    }

    public PastaLida ListarPasta(string caminho, int maximoItens)
    {
        var normalizado = Normalizar(caminho);
        Conferir(normalizado, gravacao: false); // antes de abrir (recusa clara) e depois, pelo caminho de verdade
        string real;
        using (var pasta = AbrirPasta(normalizado))
        {
            real = CaminhoReal(pasta);
        }

        Conferir(real, gravacao: false);

        var opcoes = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            AttributesToSkip = 0, // mostra também ocultos e de sistema: o técnico precisa ver o que existe
            RecurseSubdirectories = false,
            ReturnSpecialDirectories = false
        };

        var todos = new DirectoryInfo(real).EnumerateFileSystemInfos("*", opcoes)
            .Select(i => i is DirectoryInfo
                ? new ItemPastaAgente(i.Name, true, null, Data(i))
                : new ItemPastaAgente(i.Name, false, ((FileInfo)i).Length, Data(i)))
            .OrderByDescending(i => i.Pasta)
            .ThenBy(i => i.Nome, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new PastaLida(real, [.. todos.Take(maximoItens)], Math.Max(0, todos.Count - maximoItens));
    }

    public ArquivoAberto AbrirLeitura(string caminho)
    {
        var normalizado = Normalizar(caminho);
        Conferir(normalizado, gravacao: false);

        // ReadWrite + Delete: arquivos em uso (logs) também podem ser copiados; o hash vale para o que foi lido.
        var fluxo = new FileStream(normalizado, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 0, FileOptions.SequentialScan);
        try
        {
            var real = CaminhoReal(fluxo.SafeFileHandle);
            Conferir(real, gravacao: false);
            var tamanho = fluxo.Length;
            if (tamanho > LimitesArquivos.MaximoBytes)
            {
                throw new ArquivoRecusadoException(
                    $"O arquivo tem {tamanho / (1024.0 * 1024):F1} MB; o limite da transferência é {LimitesArquivos.MaximoBytes / (1024 * 1024)} MB.");
            }

            return new ArquivoAberto(fluxo, real, tamanho, null);
        }
        catch
        {
            fluxo.Dispose();
            throw;
        }
    }

    public ArquivoAberto CriarParcial(string caminhoFinal, long tamanhoBytes)
    {
        if (tamanhoBytes is < 0 or > LimitesArquivos.MaximoBytes)
        {
            throw new ArquivoRecusadoException($"O limite da transferência é {LimitesArquivos.MaximoBytes / (1024 * 1024)} MB.");
        }

        var normalizado = Normalizar(caminhoFinal);
        var nome = Path.GetFileName(normalizado);
        var pastaInformada = Path.GetDirectoryName(normalizado);
        if (string.IsNullOrEmpty(nome) || pastaInformada is null)
        {
            throw new ArquivoRecusadoException("Informe a pasta e o nome do arquivo.");
        }

        ValidarNome(nome);
        Conferir(normalizado, gravacao: true);

        string pastaReal;
        using (var pasta = AbrirPasta(pastaInformada))
        {
            pastaReal = CaminhoReal(pasta);
        }

        var final = Path.Join(pastaReal, nome);
        Conferir(final, gravacao: true);

        if (File.Exists(final) || Directory.Exists(final))
        {
            throw new ArquivoRecusadoException($"Já existe \"{nome}\" nesta pasta. O agente não sobrescreve: escolha outro nome ou outra pasta.");
        }

        if (new DriveInfo(pastaReal).AvailableFreeSpace < tamanhoBytes)
        {
            throw new ArquivoRecusadoException("Não há espaço livre suficiente nesta unidade.");
        }

        var parcial = Path.Join(pastaReal, $".{Guid.NewGuid():N}{SufixoParcial}");
        var fluxo = new FileStream(parcial, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 0);
        try
        {
            // A pasta pode ter virado um atalho entre a conferência e a criação: confere o arquivo criado de verdade.
            var parcialReal = CaminhoReal(fluxo.SafeFileHandle);
            if (!string.Equals(Path.GetDirectoryName(parcialReal), pastaReal, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArquivoRecusadoException("A pasta de destino mudou durante a preparação. Tente de novo.");
            }

            return new ArquivoAberto(fluxo, final, tamanhoBytes, parcialReal);
        }
        catch
        {
            fluxo.Dispose();
            ApagarSemErro(parcial);
            throw;
        }
    }

    public string Concluir(ArquivoAberto parcial)
    {
        var caminhoParcial = parcial.CaminhoParcial ?? throw new InvalidOperationException("Não é uma gravação.");
        try
        {
            ((FileStream)parcial.Fluxo).Flush(flushToDisk: true);
            parcial.Dispose();
            File.Move(caminhoParcial, parcial.Caminho, overwrite: false);
            return parcial.Caminho;
        }
        catch (IOException) when (File.Exists(parcial.Caminho))
        {
            ApagarSemErro(caminhoParcial);
            throw new ArquivoRecusadoException(
                $"Alguém criou \"{Path.GetFileName(parcial.Caminho)}\" nesta pasta durante o envio. Nada foi sobrescrito.");
        }
        catch
        {
            ApagarSemErro(caminhoParcial);
            throw;
        }
    }

    public void Descartar(ArquivoAberto parcial)
    {
        parcial.Dispose();
        if (parcial.CaminhoParcial is { } caminho)
        {
            ApagarSemErro(caminho);
        }
    }

    // ---------- Regras de caminho ----------

    /// <summary>Confere o formato e devolve o caminho completo (ainda sem seguir atalhos).</summary>
    internal static string Normalizar(string? caminho)
    {
        if (string.IsNullOrWhiteSpace(caminho) || caminho.Length > LimitesArquivos.MaximoCaracteresCaminho || caminho.Any(char.IsControl))
        {
            throw new ArquivoRecusadoException("Caminho inválido.");
        }

        var c = caminho.Trim().Replace('/', '\\');
        if (c.Length == 2 && c[1] == ':')
        {
            c += '\\'; // "C:" sozinho seria "pasta atual da unidade C"
        }

        if (c.Length < 3 || !char.IsAsciiLetter(c[0]) || c[1] != ':' || c[2] != '\\')
        {
            throw new ArquivoRecusadoException("Use um caminho completo numa unidade deste computador (ex.: C:\\Users). Pastas de rede não são aceitas.");
        }

        if (c.IndexOf(':', 2) >= 0 || c.IndexOfAny(['*', '?', '<', '>', '"', '|']) >= 0)
        {
            throw new ArquivoRecusadoException("O caminho tem caracteres não permitidos.");
        }

        // "." e ".." mudam de pasta; ponto ou espaço no fim são cortados pelo Windows (dois nomes para o mesmo arquivo).
        if (c[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries).Any(p => p is "." or ".." || p.EndsWith('.') || p.EndsWith(' ')))
        {
            throw new ArquivoRecusadoException("O caminho tem partes não permitidas (\".\", \"..\" ou nome terminando em ponto ou espaço).");
        }

        return Path.GetFullPath(c);
    }

    internal static void ValidarNome(string nome)
    {
        if (nome.Length > LimitesArquivos.MaximoCaracteresNome)
        {
            throw new ArquivoRecusadoException($"O nome do arquivo deve ter no máximo {LimitesArquivos.MaximoCaracteresNome} caracteres.");
        }

        var semExtensao = nome.Split('.')[0].TrimEnd();
        if (NomesReservados.Contains(semExtensao))
        {
            throw new ArquivoRecusadoException($"\"{nome}\" é um nome reservado do Windows.");
        }

        if (nome.EndsWith(SufixoParcial, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArquivoRecusadoException($"Nomes terminados em {SufixoParcial} são reservados para cópias em andamento.");
        }
    }

    /// <summary>Recusa caminhos (já de verdade) dentro das pastas protegidas.</summary>
    internal void Conferir(string real, bool gravacao)
    {
        if (_protegidas.Any(p => Dentro(real, p)))
        {
            throw new ArquivoRecusadoException("Esta pasta é protegida pelo agente (dados do agente, registro ou chaves do Windows).");
        }

        if (gravacao && _semGravacao.Any(p => Dentro(real, p)))
        {
            throw new ArquivoRecusadoException("O agente não grava arquivos na pasta do Windows nem na pasta de instalação do agente.");
        }
    }

    private static bool Dentro(string caminho, string pasta) =>
        string.Equals(caminho.TrimEnd('\\'), pasta, StringComparison.OrdinalIgnoreCase)
        || caminho.StartsWith(pasta + '\\', StringComparison.OrdinalIgnoreCase);

    /// <summary>O caminho como informado e, se a pasta existir, o de verdade (ex.: nomes curtos 8.3 expandidos).</summary>
    private static IEnumerable<string> FormasDoCaminho(string pasta)
    {
        var cheio = Path.GetFullPath(pasta).TrimEnd('\\');
        yield return cheio;

        string? real = null;
        try
        {
            using var identificador = AbrirPasta(cheio);
            real = CaminhoReal(identificador).TrimEnd('\\');
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArquivoRecusadoException)
        {
            // Pasta que ainda não existe: vale a forma informada.
        }

        if (real is not null)
        {
            yield return real;
        }
    }

    private static DateTimeOffset? Data(FileSystemInfo item)
    {
        try
        {
            return new DateTimeOffset(item.LastWriteTimeUtc, TimeSpan.Zero);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static void ApagarSemErro(string caminho)
    {
        try
        {
            File.Delete(caminho);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Fica para trás com o sufixo .jphd-parcial; o log da transferência registra a falha.
        }
    }

    // ---------- Win32 ----------

    private const uint FileReadAttributes = 0x80;
    private const uint FileShareTodos = 0x1 | 0x2 | 0x4;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000; // necessário para abrir uma pasta

    private static SafeFileHandle AbrirPasta(string caminho)
    {
        var identificador = CreateFileW(caminho, FileReadAttributes, FileShareTodos, IntPtr.Zero, OpenExisting, FileFlagBackupSemantics, IntPtr.Zero);
        if (identificador.IsInvalid)
        {
            var erro = Marshal.GetLastPInvokeError();
            identificador.Dispose();
            throw erro switch
            {
                2 or 3 => new DirectoryNotFoundException($"Pasta não encontrada: {caminho}"),
                5 => new UnauthorizedAccessException($"Acesso negado: {caminho}"),
                _ => new IOException($"Não foi possível abrir {caminho} (erro {erro}).")
            };
        }

        if (!Directory.Exists(caminho))
        {
            identificador.Dispose();
            throw new ArquivoRecusadoException("O caminho informado não é uma pasta.");
        }

        return identificador;
    }

    /// <summary>Caminho de verdade de um identificador aberto (atalhos resolvidos). Pastas de rede são recusadas.</summary>
    private static string CaminhoReal(SafeFileHandle identificador)
    {
        var buffer = new char[LimitesArquivos.MaximoCaracteresCaminho + 64];
        var tamanho = GetFinalPathNameByHandleW(identificador, buffer, (uint)buffer.Length, 0);
        if (tamanho == 0 || tamanho >= buffer.Length)
        {
            throw new ArquivoRecusadoException("Não foi possível conferir o caminho de verdade deste item.");
        }

        var caminho = new string(buffer, 0, (int)tamanho);
        if (caminho.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArquivoRecusadoException("Pastas de rede não são aceitas.");
        }

        if (caminho.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            caminho = caminho[4..];
        }

        if (caminho.Length < 3 || caminho[1] != ':')
        {
            throw new ArquivoRecusadoException("Este item não está numa unidade local.");
        }

        return caminho;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(
        string nome, uint acesso, uint compartilhamento, IntPtr seguranca, uint disposicao, uint atributos, IntPtr modelo);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetFinalPathNameByHandleW(SafeFileHandle identificador, [Out] char[] caminho, uint tamanho, uint opcoes);
}
