namespace JpHelpDesk.Api.Models;

/// <summary>
/// Trilha de auditoria do Remote Management: quem fez o quê, em qual equipamento e quando.
/// Somente inserção: registros de auditoria nunca são alterados.
/// </summary>
public class EventoAuditoria
{
    public long Id { get; set; }

    /// <summary>Ação no formato UPPER_SNAKE_CASE, ex.: "DISPOSITIVO_REGISTRADO" (ver <see cref="AcoesAuditoria"/>).</summary>
    public string Acao { get; set; } = string.Empty;

    /// <summary>Usuário que executou a ação; nulo quando foi o próprio agente.</summary>
    public int? UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }

    public Guid? DispositivoId { get; set; }

    public string Detalhes { get; set; } = string.Empty;
    public string? Ip { get; set; }
    public DateTimeOffset OcorridoEm { get; set; }
}

/// <summary>Ações registradas na auditoria.</summary>
public static class AcoesAuditoria
{
    public const string TokenRegistroCriado = "TOKEN_REGISTRO_CRIADO";
    public const string TokenRegistroRevogado = "TOKEN_REGISTRO_REVOGADO";
    public const string DispositivoRegistrado = "DISPOSITIVO_REGISTRADO";
    public const string RegistroRecusado = "REGISTRO_RECUSADO";
    public const string DispositivoRevogado = "DISPOSITIVO_REVOGADO";
    public const string AutenticacaoAgenteRecusada = "AUTENTICACAO_AGENTE_RECUSADA";
    public const string InventarioSolicitado = "INVENTARIO_SOLICITADO";
    public const string ComandoSolicitado = "COMANDO_SOLICITADO";
    public const string ComandoCancelado = "COMANDO_CANCELADO";
    public const string ComandoNegado = "COMANDO_NEGADO";
    public const string PermissaoTerminalConcedida = "PERMISSAO_TERMINAL_CONCEDIDA";
    public const string PermissaoTerminalRevogada = "PERMISSAO_TERMINAL_REVOGADA";
    public const string SessaoRemotaSolicitada = "SESSAO_REMOTA_SOLICITADA";
    public const string SessaoRemotaAceita = "SESSAO_REMOTA_ACEITA";
    public const string SessaoRemotaRecusada = "SESSAO_REMOTA_RECUSADA";
    public const string SessaoRemotaEncerrada = "SESSAO_REMOTA_ENCERRADA";
    public const string SessaoRemotaControleRetirado = "SESSAO_REMOTA_CONTROLE_RETIRADO";
    public const string SessaoRemotaIniciadaSemAceite = "SESSAO_REMOTA_INICIADA_SEM_ACEITE";
    public const string PermissaoAcessoNaoAssistidoConcedida = "PERMISSAO_ACESSO_NAO_ASSISTIDO_CONCEDIDA";
    public const string PermissaoAcessoNaoAssistidoRevogada = "PERMISSAO_ACESSO_NAO_ASSISTIDO_REVOGADA";
    public const string PermissaoGerenciamentoConcedida = "PERMISSAO_GERENCIAMENTO_CONCEDIDA";
    public const string PermissaoGerenciamentoRevogada = "PERMISSAO_GERENCIAMENTO_REVOGADA";
    public const string GerenciamentoNegado = "GERENCIAMENTO_NEGADO";
    public const string ProcessoEncerrado = "PROCESSO_ENCERRADO";
    public const string ServicoIniciado = "SERVICO_INICIADO";
    public const string ServicoParado = "SERVICO_PARADO";
    public const string ServicoReiniciado = "SERVICO_REINICIADO";
    public const string AcaoGerenciamentoFalhou = "ACAO_GERENCIAMENTO_FALHOU";
    public const string PermissaoTransferenciaConcedida = "PERMISSAO_TRANSFERENCIA_CONCEDIDA";
    public const string PermissaoTransferenciaRevogada = "PERMISSAO_TRANSFERENCIA_REVOGADA";
    public const string TransferenciaNegada = "TRANSFERENCIA_NEGADA";
    public const string ArquivoBaixado = "ARQUIVO_BAIXADO";
    public const string ArquivoEnviado = "ARQUIVO_ENVIADO";
    public const string TransferenciaFalhou = "TRANSFERENCIA_FALHOU";
    public const string AlertaAberto = "ALERTA_ABERTO";
    public const string AlertaResolvido = "ALERTA_RESOLVIDO";
    public const string RegraAlertaAlterada = "REGRA_ALERTA_ALTERADA";
    public const string ServicoMonitoradoAdicionado = "SERVICO_MONITORADO_ADICIONADO";
    public const string ServicoMonitoradoRemovido = "SERVICO_MONITORADO_REMOVIDO";
    public const string AuditoriaExportada = "AUDITORIA_EXPORTADA";
}

