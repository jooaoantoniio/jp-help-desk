using System.Net;

namespace HelpDesk.Agent.Core.Configuracao;

/// <summary>
/// Configuração gravada pelo instalador em %ProgramData%\JpHelpDesk\Agent\agent.json.
/// </summary>
/// <param name="ServidorUrl">Endereço do HelpDesk (ex.: https://helpdesk.empresa.com/).</param>
/// <param name="TokenRegistro">Token de instalação; removido do arquivo assim que o registro é concluído.</param>
/// <param name="TerminalRemoto">
/// Trava local do terminal remoto (ADR-014): só com true o agente executa comandos pedidos pelo servidor.
/// Gravado pelo instalador (TERMINAL_REMOTO=1) ou por "JpHelpDesk.Agent.exe terminal-remoto habilitar"; a pasta
/// só aceita escrita de SYSTEM/Administradores, então o servidor não consegue ligar sozinho.
/// </param>
/// <param name="AcessoNaoAssistido">
/// Trava local do acesso remoto sem aceite (ADR-015/ADR-018): só com true o agente aceita um pedido "não assistido"
/// (sem a pergunta "Permitir/Negar"; a barra aparece do mesmo jeito). Gravado pelo instalador
/// (ACESSO_NAO_ASSISTIDO=1) ou por "JpHelpDesk.Agent.exe acesso-nao-assistido habilitar"; o servidor não liga.
/// </param>
/// <param name="GerenciamentoRemoto">
/// Trava local das ações em processos e serviços (ADR-020): só com true o agente encerra processos e inicia, para ou
/// reinicia serviços. Gravado pelo instalador (GERENCIAMENTO_REMOTO=1) ou por
/// "JpHelpDesk.Agent.exe gerenciamento-remoto habilitar"; o servidor não liga. Ver as listas não depende dela.
/// </param>
/// <param name="TransferenciaArquivos">
/// Trava local da transferência de arquivos (ADR-020): só com true o agente lista pastas, envia e recebe arquivos.
/// Gravado pelo instalador (TRANSFERENCIA_ARQUIVOS=1) ou por "JpHelpDesk.Agent.exe transferencia-arquivos habilitar";
/// o servidor não liga.
/// </param>
public record ConfiguracaoAgente(
    string ServidorUrl,
    string? TokenRegistro,
    bool TerminalRemoto = false,
    bool AcessoNaoAssistido = false,
    bool GerenciamentoRemoto = false,
    bool TransferenciaArquivos = false);

/// <summary>Opções de execução (appsettings.json do serviço). Os padrões valem para produção.</summary>
public class OpcoesAgente
{
    public const string Secao = "Agente";

    /// <summary>Pasta de dados (configuração, estado e logs). Padrão: %ProgramData%\JpHelpDesk\Agent.</summary>
    public string DiretorioDados { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "JpHelpDesk", "Agent");

    /// <summary>Nome da chave CNG da identidade do agente.</summary>
    public string NomeChave { get; set; } = "JpHelpDesk.Agent.Identidade";

    /// <summary>
    /// true (produção): chave no repositório da máquina, acessível só a SYSTEM/Administradores.
    /// false: chave no perfil do usuário — apenas para desenvolvimento sem elevação.
    /// </summary>
    public bool ChaveDeMaquina { get; set; } = true;

    /// <summary>Restringe a pasta de dados a SYSTEM e Administradores (desligar só em desenvolvimento).</summary>
    public bool ProtegerDiretorioDados { get; set; } = true;

    /// <summary>
    /// Aceita http:// somente para localhost/127.0.0.1 (desenvolvimento). Endereços remotos exigem https sempre.
    /// </summary>
    public bool PermitirHttpLocal { get; set; }

    public int IntervaloHeartbeatSegundos { get; set; } = 30;

    /// <summary>
    /// De quanto em quanto tempo o inventário é coletado de novo enquanto conectado. Só é enviado se algo
    /// mudou; a primeira coleta depois de iniciar e os pedidos do técnico são sempre enviados.
    /// </summary>
    public double IntervaloInventarioHoras { get; set; } = 6;

    /// <summary>Primeiro atraso de reconexão; dobra a cada falha até <see cref="AtrasoMaximoReconexaoSegundos"/>.</summary>
    public double AtrasoInicialReconexaoSegundos { get; set; } = 1;

    public double AtrasoMaximoReconexaoSegundos { get; set; } = 60;

    /// <summary>Espera antes de tentar de novo quando o token de instalação é recusado (erro de configuração).</summary>
    public int EsperaTokenRecusadoMinutos { get; set; } = 5;
}

public static class ValidadorServidor
{
    /// <summary>
    /// Valida e normaliza o endereço do servidor. Canais sempre protegidos: https obrigatório,
    /// exceto http em loopback quando explicitamente permitido (desenvolvimento).
    /// </summary>
    /// <exception cref="ConfiguracaoInvalidaException">Endereço inválido ou inseguro.</exception>
    public static Uri Validar(string? url, bool permitirHttpLocal)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            throw new ConfiguracaoInvalidaException("ServidorUrl ausente ou inválida.");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new ConfiguracaoInvalidaException("ServidorUrl não pode conter usuário/senha, query string ou fragmento.");
        }

        var ehLocal = uri.IsLoopback || (IPAddress.TryParse(uri.Host, out var ip) && IPAddress.IsLoopback(ip));
        var aceito = uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && permitirHttpLocal && ehLocal);
        if (!aceito)
        {
            throw new ConfiguracaoInvalidaException(
                $"ServidorUrl deve usar https:// (recebido {uri.Scheme}://{uri.Host}). http só é aceito em localhost no modo de desenvolvimento.");
        }

        // Barra final: as rotas relativas (api/..., hubs/...) ficam abaixo do caminho base (ex.: /helpdesk/).
        var texto = uri.GetLeftPart(UriPartial.Path);
        return new Uri(texto.EndsWith('/') ? texto : texto + "/");
    }
}

/// <summary>Configuração ausente, inválida ou insegura: o agente não deve tentar se conectar.</summary>
public class ConfiguracaoInvalidaException(string message) : Exception(message);
