using System.Security.Cryptography;
using HelpDesk.Agent.Core.Armazenamento;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Identidade;
using HelpDesk.Agent.Core.Sistema;

namespace HelpDesk.Agent.Tests;

/// <summary>Chave em memória (os testes do CNG real estão em ProvedorChaveCngTests).</summary>
internal sealed class ChaveDeTeste : IChaveAgente
{
    private readonly ECDsa _ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public byte[] ChavePublica => _ecdsa.ExportSubjectPublicKeyInfo();

    public byte[] Assinar(byte[] dados) => _ecdsa.SignData(dados, HashAlgorithmName.SHA256);

    public bool Verificar(byte[] dados, byte[] assinatura) => _ecdsa.VerifyData(dados, assinatura, HashAlgorithmName.SHA256);

    public void Dispose() => _ecdsa.Dispose();
}

internal sealed class ProvedorChaveDeTeste : IProvedorChave
{
    public int Criadas { get; private set; }
    private bool _existe;

    public bool Existe() => _existe;

    public IChaveAgente ObterOuCriar()
    {
        if (!_existe)
        {
            Criadas++;
        }

        _existe = true;
        return new ChaveDeTeste();
    }

    public void Excluir() => _existe = false;
}

internal sealed class ConfiguracaoEmMemoria(string servidor, string? token) : IFonteConfiguracao
{
    public ConfiguracaoAgente Atual { get; set; } = new(servidor, token);

    public ConfiguracaoAgente Ler() => Atual;

    public void RemoverTokenRegistro() => Atual = Atual with { TokenRegistro = null };
}

internal sealed class EstadoEmMemoria : IRepositorioEstado
{
    public EstadoAgente? Atual { get; set; }

    public EstadoAgente? Ler() => Atual;

    public void Salvar(EstadoAgente estado) => Atual = estado;

    public void Apagar() => Atual = null;
}

internal sealed class ColetorInventarioDeTeste : IColetorInventario
{
    public int Coletas;

    public InventarioAgente Coletar()
    {
        Interlocked.Increment(ref Coletas);
        return new InventarioAgente(DateTimeOffset.UtcNow,
            new HardwareInventario("Fabricante", "Modelo", "SN1", "CPU", 4, 8, 8L << 30), [], [], [], [], []);
    }
}

internal sealed class SistemaDeTeste : IInformacoesSistema
{
    public IdentificacaoAgente Obter() =>
        new("PC-TESTE", "empresa.local", "Microsoft Windows 11 Pro", "10.0.26100.1", "Client", "X64", "1.0.0");
}
