using System.Security.Cryptography;
using System.Security.Principal;
using HelpDesk.Agent.Core.Armazenamento;
using HelpDesk.Agent.Core.Configuracao;
using HelpDesk.Agent.Core.Contratos;
using HelpDesk.Agent.Core.Identidade;

namespace HelpDesk.Agent.Tests.Core;

public class ValidadorServidorTests
{
    [Theory]
    [InlineData("https://helpdesk.empresa.com", "https://helpdesk.empresa.com/")]
    [InlineData("https://helpdesk.empresa.com/suporte", "https://helpdesk.empresa.com/suporte/")]
    [InlineData("  https://helpdesk.empresa.com:8443/  ", "https://helpdesk.empresa.com:8443/")]
    public void Https_e_aceito_e_normalizado_com_barra_final(string url, string esperado)
    {
        Assert.Equal(esperado, ValidadorServidor.Validar(url, permitirHttpLocal: false).ToString());
    }

    [Theory]
    [InlineData("http://helpdesk.empresa.com", true)]   // http remoto: nunca
    [InlineData("http://192.168.0.10", true)]
    [InlineData("http://localhost:5288", false)]        // http local sem a opção de desenvolvimento
    [InlineData("ftp://helpdesk.empresa.com", true)]
    [InlineData("https://usuario:senha@helpdesk.empresa.com", true)]
    [InlineData("https://helpdesk.empresa.com/?x=1", true)]
    [InlineData("helpdesk.empresa.com", true)]
    [InlineData("", true)]
    public void Endereco_inseguro_ou_invalido_e_recusado(string url, bool permitirHttpLocal)
    {
        Assert.Throws<ConfiguracaoInvalidaException>(() => ValidadorServidor.Validar(url, permitirHttpLocal));
    }

    [Theory]
    [InlineData("http://localhost:5288")]
    [InlineData("http://127.0.0.1:5288")]
    [InlineData("http://[::1]:5288")]
    public void Http_local_so_com_opcao_de_desenvolvimento(string url)
    {
        Assert.Equal("http", ValidadorServidor.Validar(url, permitirHttpLocal: true).Scheme);
    }
}

/// <summary>
/// Chave CNG real. Os testes usam o escopo do usuário (não exige administrador) com nome aleatório;
/// o escopo de máquina usa o mesmo código com outra flag.
/// </summary>
public sealed class ProvedorChaveCngTests : IDisposable
{
    private readonly string _nome = $"JpHelpDesk.Agent.Teste.{Guid.NewGuid():N}";
    private readonly ProvedorChaveCng _provedor;

    public ProvedorChaveCngTests() => _provedor = new ProvedorChaveCng(_nome, chaveDeMaquina: false);

    [Fact]
    public void Chave_e_ecdsa_p256_persistente_e_assina_no_formato_do_backend()
    {
        Assert.False(_provedor.Existe());

        byte[] publica;
        using (var chave = _provedor.ObterOuCriar())
        {
            publica = chave.ChavePublica;
        }

        Assert.True(_provedor.Existe());

        // Reaberta (como após reiniciar o serviço): mesma identidade.
        using var reaberta = _provedor.ObterOuCriar();
        Assert.Equal(publica, reaberta.ChavePublica);

        var id = Guid.NewGuid();
        var assinatura = reaberta.Assinar(ProtocoloAgente.MensagemDesafio(id, "desafio"));

        using var verificador = ECDsa.Create();
        verificador.ImportSubjectPublicKeyInfo(publica, out _);
        Assert.Equal(ECCurve.NamedCurves.nistP256.Oid.Value, verificador.ExportParameters(false).Curve.Oid.Value);
        Assert.True(verificador.VerifyData(ProtocoloAgente.MensagemDesafio(id, "desafio"), assinatura, HashAlgorithmName.SHA256));
        Assert.False(verificador.VerifyData(ProtocoloAgente.MensagemDesafio(id, "outro"), assinatura, HashAlgorithmName.SHA256));
    }

    [Fact]
    public void Chave_privada_nao_pode_ser_exportada()
    {
        using var _ = _provedor.ObterOuCriar();

        using var cng = CngKey.Open(_nome, CngProvider.MicrosoftSoftwareKeyStorageProvider);
        Assert.Equal(CngExportPolicies.None, cng.ExportPolicy);
        Assert.Throws<CryptographicException>(() => cng.Export(CngKeyBlobFormat.EccPrivateBlob));
        using var ecdsa = new ECDsaCng(cng);
        Assert.Throws<CryptographicException>(() => ecdsa.ExportParameters(includePrivateParameters: true));
        Assert.Throws<CryptographicException>(() => ecdsa.ExportPkcs8PrivateKey());
    }

    [Fact]
    public void Excluir_remove_a_chave()
    {
        using (_provedor.ObterOuCriar())
        {
        }

        _provedor.Excluir();

        Assert.False(_provedor.Existe());
    }

    public void Dispose() => _provedor.Excluir();
}

public sealed class ArquivosAgenteTests : IDisposable
{
    private readonly string _pasta = Directory.CreateTempSubdirectory("jpagent-").FullName;

    [Fact]
    public void Remover_token_mantem_o_servidor_e_apaga_o_token_do_disco()
    {
        var caminho = Path.Combine(_pasta, "agent.json");
        File.WriteAllText(caminho, """{ "servidorUrl": "https://helpdesk.empresa.com", "tokenRegistro": "jpa_segredo123" }""");
        var arquivo = new ArquivoConfiguracao(caminho);

        arquivo.RemoverTokenRegistro();

        Assert.Equal(new ConfiguracaoAgente("https://helpdesk.empresa.com", null), arquivo.Ler());
        Assert.DoesNotContain("jpa_segredo123", File.ReadAllText(caminho));
        Assert.False(File.Exists(caminho + ".tmp"));
    }

    [Fact]
    public void Configuracao_ausente_ou_corrompida_gera_erro_de_configuracao()
    {
        var caminho = Path.Combine(_pasta, "agent.json");
        Assert.Throws<ConfiguracaoInvalidaException>(() => new ArquivoConfiguracao(caminho).Ler());

        File.WriteAllText(caminho, "{ isso não é json");
        Assert.Throws<ConfiguracaoInvalidaException>(() => new ArquivoConfiguracao(caminho).Ler());
    }

    [Fact]
    public void Estado_e_gravado_e_lido_e_corrompido_vira_nulo()
    {
        var caminho = Path.Combine(_pasta, "estado.json");
        var repositorio = new ArquivoEstado(caminho);
        var estado = new EstadoAgente(Guid.NewGuid(), "https://helpdesk.empresa.com/", DateTimeOffset.UtcNow);

        Assert.Null(repositorio.Ler());
        repositorio.Salvar(estado);
        Assert.Equal(estado, repositorio.Ler());

        File.WriteAllText(caminho, "corrompido");
        Assert.Null(repositorio.Ler());
    }

    [Fact]
    public void Pasta_comum_nao_e_considerada_protegida()
    {
        Assert.False(ProtecaoDiretorio.EstaProtegido(_pasta));
    }

    [Fact]
    public void Protecao_deixa_somente_system_e_administradores()
    {
        using var identidade = WindowsIdentity.GetCurrent();
        Assert.SkipUnless(new WindowsPrincipal(identidade).IsInRole(WindowsBuiltInRole.Administrator),
            "Requer administrador (no CI o runner Windows é administrador).");

        var pasta = Path.Combine(_pasta, "dados");
        ProtecaoDiretorio.Aplicar(pasta);

        Assert.True(ProtecaoDiretorio.EstaProtegido(pasta));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_pasta, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
