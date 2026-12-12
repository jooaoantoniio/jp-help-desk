namespace JpHelpDesk.Api.Models;

/// <summary>
/// Computador com o Windows Agent instalado (Remote Management).
/// Cada instalação tem identidade própria: um par de chaves ECDSA gerado na máquina,
/// do qual o servidor conhece apenas a chave pública.
/// </summary>
public class Dispositivo
{
    /// <summary>Identificador da instalação (GUID gerado pelo servidor no registro).</summary>
    public Guid Id { get; set; }

    public string Hostname { get; set; } = string.Empty;
    public string? Dominio { get; set; }

    /// <summary>Ex.: "Microsoft Windows Server 2022 Datacenter".</summary>
    public string SistemaOperacional { get; set; } = string.Empty;

    /// <summary>Versão e build do Windows, ex.: "10.0.20348".</summary>
    public string VersaoSistema { get; set; } = string.Empty;

    /// <summary>"Client", "Server" (Desktop Experience) ou "Server Core" (registro InstallationType).</summary>
    public string TipoInstalacao { get; set; } = string.Empty;

    /// <summary>Ex.: "X64", "Arm64".</summary>
    public string Arquitetura { get; set; } = string.Empty;

    public string VersaoAgente { get; set; } = string.Empty;

    /// <summary>Chave pública ECDSA P-256 do agente (SubjectPublicKeyInfo, DER).</summary>
    public byte[] ChavePublica { get; set; } = [];

    /// <summary>SHA-256 da chave pública em hexadecimal, para conferência visual pelo administrador.</summary>
    public string ImpressaoDigitalChave { get; set; } = string.Empty;

    public DateTimeOffset RegistradoEm { get; set; }
    public DateTimeOffset? UltimoContatoEm { get; set; }
    public string? UltimoIp { get; set; }

    /// <summary>False quando o administrador revoga o dispositivo: o agente deixa de autenticar.</summary>
    public bool Ativo { get; set; } = true;

    public DateTimeOffset? RevogadoEm { get; set; }

    /// <summary>
    /// Terminal remoto liberado na própria máquina (instalador TERMINAL_REMOTO=1), informado pelo agente a cada
    /// conexão. Só leitura para o servidor: quem libera é o administrador local; o agente recusa comandos sem isso.
    /// </summary>
    public bool TerminalRemotoHabilitado { get; set; }

    /// <summary>
    /// Acesso remoto sem aceite liberado na própria máquina (instalador ACESSO_NAO_ASSISTIDO=1), informado pelo agente
    /// a cada conexão (ADR-018). Só leitura para o servidor; o agente confere a trava de novo em cada pedido.
    /// </summary>
    public bool AcessoNaoAssistidoHabilitado { get; set; }

    /// <summary>
    /// Ações em processos e serviços liberadas na própria máquina (instalador GERENCIAMENTO_REMOTO=1), informado pelo
    /// agente a cada conexão (ADR-020). Só leitura para o servidor; o agente confere a trava de novo em cada pedido.
    /// </summary>
    public bool GerenciamentoRemotoHabilitado { get; set; }

    /// <summary>
    /// Transferência de arquivos liberada na própria máquina (instalador TRANSFERENCIA_ARQUIVOS=1), informado pelo
    /// agente a cada conexão (ADR-020). Só leitura para o servidor; o agente confere a trava de novo em cada pedido.
    /// </summary>
    public bool TransferenciaArquivosHabilitado { get; set; }

    public int? TokenRegistroId { get; set; }
    public TokenRegistroAgente? TokenRegistro { get; set; }
}
