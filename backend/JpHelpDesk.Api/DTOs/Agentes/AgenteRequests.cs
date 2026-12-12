using System.ComponentModel.DataAnnotations;
using JpHelpDesk.Api.DTOs.Common;
using JpHelpDesk.Api.Models;

namespace JpHelpDesk.Api.DTOs.Agentes;

/// <summary>
/// Dados do computador informados pelo agente (no registro e a cada conexão, para refletir mudanças
/// como troca de hostname ou atualização do Windows).
/// </summary>
public class IdentificacaoAgente : IValidatableObject
{
    /// <example>SRV-ARQUIVOS01</example>
    [Required(ErrorMessage = "O hostname é obrigatório.")]
    [TamanhoTexto(255, ErrorMessage = "O hostname deve ter no máximo 255 caracteres.")]
    public string Hostname { get; set; } = string.Empty;

    /// <example>empresa.local</example>
    [StringLength(255, ErrorMessage = "O domínio deve ter no máximo 255 caracteres.")]
    public string? Dominio { get; set; }

    /// <example>Microsoft Windows Server 2022 Datacenter</example>
    [Required(ErrorMessage = "O sistema operacional é obrigatório.")]
    [TamanhoTexto(200, ErrorMessage = "O sistema operacional deve ter no máximo 200 caracteres.")]
    public string SistemaOperacional { get; set; } = string.Empty;

    /// <example>10.0.20348</example>
    [Required(ErrorMessage = "A versão do sistema é obrigatória.")]
    [TamanhoTexto(50, ErrorMessage = "A versão do sistema deve ter no máximo 50 caracteres.")]
    public string VersaoSistema { get; set; } = string.Empty;

    /// <summary>Valor de InstallationType do Windows: "Client", "Server" ou "Server Core".</summary>
    /// <example>Server Core</example>
    [Required(ErrorMessage = "O tipo de instalação é obrigatório.")]
    [TamanhoTexto(30, ErrorMessage = "O tipo de instalação deve ter no máximo 30 caracteres.")]
    public string TipoInstalacao { get; set; } = string.Empty;

    /// <example>X64</example>
    [Required(ErrorMessage = "A arquitetura é obrigatória.")]
    [TamanhoTexto(20, ErrorMessage = "A arquitetura deve ter no máximo 20 caracteres.")]
    public string Arquitetura { get; set; } = string.Empty;

    /// <example>1.0.0</example>
    [Required(ErrorMessage = "A versão do agente é obrigatória.")]
    [TamanhoTexto(50, ErrorMessage = "A versão do agente deve ter no máximo 50 caracteres.")]
    public string VersaoAgente { get; set; } = string.Empty;

    /// <summary>
    /// Terminal remoto liberado na máquina pelo administrador local (instalador TERMINAL_REMOTO=1).
    /// Agentes da Fase 1/2 não enviam: fica false.
    /// </summary>
    public bool TerminalRemoto { get; set; }

    /// <summary>
    /// Acesso não assistido liberado na máquina pelo administrador local (instalador ACESSO_NAO_ASSISTIDO=1).
    /// Agentes anteriores à Fase 4 (parte 4) não enviam: fica false.
    /// </summary>
    public bool AcessoNaoAssistido { get; set; }

    /// <summary>
    /// Ações em processos e serviços liberadas na máquina pelo administrador local (instalador GERENCIAMENTO_REMOTO=1).
    /// Agentes anteriores à Fase 5 não enviam: fica false.
    /// </summary>
    public bool GerenciamentoRemoto { get; set; }

    /// <summary>
    /// Transferência de arquivos liberada na máquina pelo administrador local (instalador TRANSFERENCIA_ARQUIVOS=1).
    /// Agentes anteriores à Fase 5 (parte 5b) não enviam: fica false.
    /// </summary>
    public bool TransferenciaArquivos { get; set; }

    /// <summary>
    /// Sessões do Windows com tela (console e RDP), para o técnico escolher qual acessar. Agentes anteriores à
    /// Fase 4 (parte 4c) não enviam: fica vazio e o agente escolhe sozinho.
    /// </summary>
    public List<SessaoWindowsAgente>? Sessoes { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Sessoes is null)
        {
            yield break;
        }

        if (Sessoes.Count > LimitesSessaoRemota.MaximoSessoesWindows)
        {
            yield return new ValidationResult(
                $"Informe no máximo {LimitesSessaoRemota.MaximoSessoesWindows} sessões do Windows.", [nameof(Sessoes)]);
            yield break;
        }

        foreach (var sessao in Sessoes)
        {
            if (sessao is null
                || sessao.Id < 1
                || sessao.Usuario is { Length: > 256 }
                || sessao.Tipo is not (TiposSessaoWindows.Console or TiposSessaoWindows.Rdp)
                || sessao.Estado is not (EstadosSessaoWindows.Ativa or EstadosSessaoWindows.Desconectada))
            {
                yield return new ValidationResult("Sessão do Windows inválida na identificação.", [nameof(Sessoes)]);
                yield break;
            }
        }

        if (Sessoes.Select(s => s.Id).Distinct().Count() != Sessoes.Count)
        {
            yield return new ValidationResult("Sessão do Windows repetida na identificação.", [nameof(Sessoes)]);
        }
    }
}

/// <summary>
/// Sessão do Windows com tela (espelha HelpDesk.Agent.Core.Contratos.SessaoWindowsAgente). Id é o número da sessão
/// no Windows (o mesmo de query session).
/// </summary>
public record SessaoWindowsAgente(int Id, string? Usuario, string Tipo, string Estado);

public static class TiposSessaoWindows
{
    public const string Console = "CONSOLE";
    public const string Rdp = "RDP";
}

public static class EstadosSessaoWindows
{
    public const string Ativa = "ATIVA";
    public const string Desconectada = "DESCONECTADA";
}

/// <summary>
/// Primeiro contato de uma instalação nova: troca o token de instalação por uma identidade própria.
/// </summary>
public class RegistroAgenteRequest : IdentificacaoAgente
{
    /// <summary>Token de instalação criado por um ADMIN no HelpDesk.</summary>
    [Required(ErrorMessage = "O token de registro é obrigatório.")]
    [TamanhoTexto(100, ErrorMessage = "Token de registro inválido.")]
    public string TokenRegistro { get; set; } = string.Empty;

    /// <summary>Chave pública ECDSA P-256 do agente (SubjectPublicKeyInfo DER em Base64).</summary>
    [Required(ErrorMessage = "A chave pública é obrigatória.")]
    [TamanhoTexto(300, ErrorMessage = "Chave pública inválida.")]
    public string ChavePublica { get; set; } = string.Empty;
}

public record RegistroAgenteResponse(Guid DispositivoId);

public class DesafioAgenteRequest
{
    [Required(ErrorMessage = "O ID do dispositivo é obrigatório.")]
    public Guid? DispositivoId { get; set; }
}

public record DesafioAgenteResponse(string Desafio, DateTimeOffset ExpiraEm);

public class AutenticacaoAgenteRequest
{
    [Required(ErrorMessage = "O ID do dispositivo é obrigatório.")]
    public Guid? DispositivoId { get; set; }

    [Required(ErrorMessage = "O desafio é obrigatório.")]
    [TamanhoTexto(100, ErrorMessage = "Desafio inválido.")]
    public string Desafio { get; set; } = string.Empty;

    /// <summary>Assinatura ECDSA (IEEE P1363) da mensagem do desafio, em Base64.</summary>
    [Required(ErrorMessage = "A assinatura é obrigatória.")]
    [TamanhoTexto(200, ErrorMessage = "Assinatura inválida.")]
    public string Assinatura { get; set; } = string.Empty;
}

public record AutenticacaoAgenteResponse(string Token, DateTimeOffset ExpiraEm);

/// <summary>Registro de log enviado pelo agente pelo hub.</summary>
public record LogAgenteEntrada(string Nivel, string Origem, string Mensagem, DateTimeOffset OcorridoEm);
