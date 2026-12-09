using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace HelpDesk.Agent.Core.Identidade;

/// <summary>
/// Credencial do agente: assina desafios sem nunca expor a chave privada ao restante do código.
/// </summary>
public interface IChaveAgente : IDisposable
{
    /// <summary>Chave pública (SubjectPublicKeyInfo DER) enviada no registro.</summary>
    byte[] ChavePublica { get; }

    /// <summary>ECDSA P-256 + SHA-256, assinatura no formato IEEE P1363 (o que o backend verifica).</summary>
    byte[] Assinar(byte[] dados);
}

public interface IProvedorChave
{
    bool Existe();

    /// <summary>Abre a chave existente ou cria uma nova.</summary>
    IChaveAgente ObterOuCriar();

    /// <summary>Apaga a chave (ex.: dispositivo registrado de novo após perda do estado).</summary>
    void Excluir();
}

/// <summary>
/// Chave ECDSA P-256 no CNG (Cryptography Next Generation) do Windows.
/// </summary>
/// <remarks>
/// <para>Proteções:</para>
/// <list type="bullet">
/// <item>Política de exportação "nenhuma": nem o próprio agente consegue ler a chave privada; só pede assinaturas ao CNG.</item>
/// <item>Repositório da máquina (<c>MachineKey</c>): o arquivo fica em %ProgramData%\Microsoft\Crypto\Keys com ACL
/// do Windows restrita a SYSTEM e Administradores; a chave é cifrada com DPAPI de máquina.</item>
/// <item>Uso restrito a assinatura (<c>KeyUsage = Signing</c>).</item>
/// <item>Copiar a pasta do agente para outro computador não leva a chave.</item>
/// </list>
/// Evolução prevista: com TPM 2.0, trocar o provedor por "Microsoft Platform Crypto Provider" (mesma API).
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class ProvedorChaveCng(string nome, bool chaveDeMaquina) : IProvedorChave
{
    private static readonly CngProvider Provedor = CngProvider.MicrosoftSoftwareKeyStorageProvider;

    private CngKeyOpenOptions OpcoesAbertura => chaveDeMaquina ? CngKeyOpenOptions.MachineKey : CngKeyOpenOptions.None;

    public bool Existe() => CngKey.Exists(nome, Provedor, OpcoesAbertura);

    public IChaveAgente ObterOuCriar()
    {
        var chave = Existe() ? CngKey.Open(nome, Provedor, OpcoesAbertura) : Criar();

        if (chave.Algorithm != CngAlgorithm.ECDsaP256)
        {
            chave.Dispose();
            throw new CryptographicException($"A chave '{nome}' existe, mas não é ECDSA P-256.");
        }

        return new ChaveCng(chave);
    }

    public void Excluir()
    {
        if (Existe())
        {
            using var chave = CngKey.Open(nome, Provedor, OpcoesAbertura);
            chave.Delete();
        }
    }

    private CngKey Criar() => CngKey.Create(CngAlgorithm.ECDsaP256, nome, new CngKeyCreationParameters
    {
        Provider = Provedor,
        KeyCreationOptions = chaveDeMaquina ? CngKeyCreationOptions.MachineKey : CngKeyCreationOptions.None,
        ExportPolicy = CngExportPolicies.None,
        KeyUsage = CngKeyUsages.Signing
    });

    private sealed class ChaveCng : IChaveAgente
    {
        private readonly CngKey _chave;
        private readonly ECDsaCng _ecdsa;

        public ChaveCng(CngKey chave)
        {
            _chave = chave;
            _ecdsa = new ECDsaCng(chave);
            // Exporta só a parte pública (sempre permitido, mesmo com ExportPolicy = None).
            ChavePublica = _ecdsa.ExportSubjectPublicKeyInfo();
        }

        public byte[] ChavePublica { get; }

        public byte[] Assinar(byte[] dados) => _ecdsa.SignData(dados, HashAlgorithmName.SHA256);

        public void Dispose()
        {
            _ecdsa.Dispose();
            _chave.Dispose();
        }
    }
}
