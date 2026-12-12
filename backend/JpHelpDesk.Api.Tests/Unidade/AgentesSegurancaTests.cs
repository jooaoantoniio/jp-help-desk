using System.Security.Cryptography;
using JpHelpDesk.Api.DTOs.Agentes;
using JpHelpDesk.Api.Services.Agentes;
using Microsoft.Extensions.Caching.Memory;

namespace JpHelpDesk.Api.Tests.Unidade;

public class AgentesSegurancaTests
{
    [Fact]
    public void Assinatura_valida_e_aceita_e_mensagem_alterada_e_recusada()
    {
        using var chave = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publica = chave.ExportSubjectPublicKeyInfo();
        var id = Guid.NewGuid();
        var assinatura = chave.SignData(ChavePublicaAgente.MensagemDesafio(id, "abc"), HashAlgorithmName.SHA256);

        Assert.True(ChavePublicaAgente.VerificarAssinatura(publica, ChavePublicaAgente.MensagemDesafio(id, "abc"), assinatura));
        Assert.False(ChavePublicaAgente.VerificarAssinatura(publica, ChavePublicaAgente.MensagemDesafio(id, "abd"), assinatura));
        // A mesma assinatura não serve para outro dispositivo.
        Assert.False(ChavePublicaAgente.VerificarAssinatura(publica, ChavePublicaAgente.MensagemDesafio(Guid.NewGuid(), "abc"), assinatura));
    }

    [Fact]
    public void Somente_ecdsa_p256_e_aceita()
    {
        using var p256 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        using var rsa = RSA.Create(2048);

        Assert.True(ChavePublicaAgente.EhValida(p256.ExportSubjectPublicKeyInfo()));
        Assert.False(ChavePublicaAgente.EhValida(p384.ExportSubjectPublicKeyInfo()));
        Assert.False(ChavePublicaAgente.EhValida(rsa.ExportSubjectPublicKeyInfo()));
        Assert.False(ChavePublicaAgente.EhValida([1, 2, 3]));
    }

    [Fact]
    public void Desafio_vale_uma_unica_vez_e_so_para_o_seu_dispositivo()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var desafios = new DesafiosAgente(cache);
        var id = Guid.NewGuid();
        var desafio = desafios.Criar(id);

        Assert.False(desafios.Consumir(Guid.NewGuid(), desafio));
        Assert.True(desafios.Consumir(id, desafio));
        Assert.False(desafios.Consumir(id, desafio));
    }

    [Fact]
    public void Chave_do_token_de_agente_difere_da_chave_principal()
    {
        const string principal = "chave-principal-de-teste-com-mais-de-32-caracteres";

        var derivada = AgenteTokenService.CriarChave(principal).Key;

        Assert.Equal(32, derivada.Length);
        Assert.NotEqual(Services.Security.JwtTokenService.CriarChave(principal).Key, derivada);
    }

    [Fact]
    public void Conexoes_contam_online_ate_a_ultima_cair_e_derrubar_aborta_todas()
    {
        var conexoes = new ConexoesAgentes();
        var id = Guid.NewGuid();
        var abortadas = 0;

        conexoes.Conectar(id, "a", () => abortadas++);
        conexoes.Conectar(id, "b", () => abortadas++);
        conexoes.Desconectar(id, "a");
        Assert.True(conexoes.EstaOnline(id)); // reconexão: a nova chegou antes de a antiga cair

        conexoes.Conectar(id, "c", () => abortadas++);
        Assert.Equal(2, conexoes.Derrubar(id));
        Assert.Equal(2, abortadas);
        Assert.False(conexoes.EstaOnline(id));
    }

    [Fact]
    public void Sessoes_do_Windows_valem_so_para_conexao_aberta_e_somem_com_a_ultima()
    {
        var conexoes = new ConexoesAgentes();
        var id = Guid.NewGuid();
        SessaoWindowsAgente[] sessoes = [new(1, @"EMPRESA\joao", TiposSessaoWindows.Console, EstadosSessaoWindows.Ativa)];

        conexoes.InformarSessoes(id, "a", sessoes);
        Assert.Empty(conexoes.SessoesDe(id)); // conexão que não existe (já caiu): ignorada

        conexoes.Conectar(id, "a", () => { });
        conexoes.Conectar(id, "b", () => { });
        conexoes.InformarSessoes(id, "a", sessoes);
        conexoes.Desconectar(id, "a");
        Assert.Single(conexoes.SessoesDe(id)); // reconexão: continua online

        conexoes.InformarSessoes(id, "a", []); // a conexão que caiu não sobrescreve a lista da que ficou
        Assert.Single(conexoes.SessoesDe(id));

        conexoes.Desconectar(id, "b");
        Assert.Empty(conexoes.SessoesDe(id));

        conexoes.Conectar(id, "c", () => { });
        conexoes.InformarSessoes(id, "c", sessoes);
        conexoes.Derrubar(id);
        Assert.Empty(conexoes.SessoesDe(id));
    }
}
