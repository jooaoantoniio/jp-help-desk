using System.Security.Cryptography;
using System.Text;

namespace JpHelpDesk.Api.Services.Agentes;

/// <summary>
/// Operações com a chave pública ECDSA P-256 de um agente.
/// A chave privada nunca sai da máquina: o agente prova sua identidade assinando desafios.
/// </summary>
public static class ChavePublicaAgente
{
    /// <summary>
    /// Mensagem assinada pelo agente para autenticar. O prefixo com versão impede que uma assinatura
    /// feita para outro propósito seja reaproveitada aqui, e o ID amarra a assinatura ao dispositivo.
    /// O agente monta exatamente os mesmos bytes (HelpDesk.Agent.Communication).
    /// </summary>
    public static byte[] MensagemDesafio(Guid dispositivoId, string desafio) =>
        Encoding.UTF8.GetBytes($"JPHELPDESK-AGENTE-AUTH-v1\n{dispositivoId:D}\n{desafio}");

    /// <summary>
    /// Valida uma chave pública recebida no registro: precisa ser ECDSA na curva P-256.
    /// </summary>
    public static bool EhValida(byte[] chavePublica)
    {
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(chavePublica, out var lidos);
            return lidos == chavePublica.Length
                && ecdsa.ExportParameters(includePrivateParameters: false).Curve.Oid.Value == ECCurve.NamedCurves.nistP256.Oid.Value;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>Confere a assinatura (ECDSA P-256 + SHA-256, formato IEEE P1363) da mensagem.</summary>
    public static bool VerificarAssinatura(byte[] chavePublica, byte[] mensagem, byte[] assinatura)
    {
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(chavePublica, out _);
            return ecdsa.VerifyData(mensagem, assinatura, HashAlgorithmName.SHA256);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>SHA-256 da chave pública, em hexadecimal minúsculo (64 caracteres).</summary>
    public static string ImpressaoDigital(byte[] chavePublica) =>
        Convert.ToHexStringLower(SHA256.HashData(chavePublica));
}
