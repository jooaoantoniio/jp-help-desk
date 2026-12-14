namespace JpHelpDesk.Api.Models;

/// <summary>Uma ação de auditoria como aparece para as pessoas: código técnico, rótulo e grupo.</summary>
public record AcaoAuditoria(string Codigo, string Rotulo, string Grupo);

/// <summary>
/// Rótulos e grupos de todas as ações de <see cref="AcoesAuditoria"/>. Fica no servidor porque a exportação CSV
/// também precisa deles; um teste garante que nenhuma ação nova fique sem rótulo.
/// </summary>
public static class CatalogoAuditoria
{
    public const string GrupoInstalacao = "Instalação e registro";
    public const string GrupoInventario = "Inventário";
    public const string GrupoTerminal = "Terminal remoto";
    public const string GrupoAcessoRemoto = "Acesso remoto";
    public const string GrupoGerenciamento = "Processos e serviços";
    public const string GrupoArquivos = "Transferência de arquivos";
    public const string GrupoAlertas = "Alertas";
    public const string GrupoPermissoes = "Permissões";
    public const string GrupoAuditoria = "Auditoria";

    /// <summary>Na ordem em que aparecem no filtro.</summary>
    public static IReadOnlyList<AcaoAuditoria> Acoes { get; } =
    [
        new(AcoesAuditoria.TokenRegistroCriado, "Token de instalação criado", GrupoInstalacao),
        new(AcoesAuditoria.TokenRegistroRevogado, "Token de instalação revogado", GrupoInstalacao),
        new(AcoesAuditoria.DispositivoRegistrado, "Computador registrado", GrupoInstalacao),
        new(AcoesAuditoria.RegistroRecusado, "Registro recusado", GrupoInstalacao),
        new(AcoesAuditoria.DispositivoRevogado, "Computador revogado", GrupoInstalacao),
        new(AcoesAuditoria.AutenticacaoAgenteRecusada, "Autenticação do agente recusada", GrupoInstalacao),

        new(AcoesAuditoria.InventarioSolicitado, "Inventário solicitado", GrupoInventario),

        new(AcoesAuditoria.ComandoSolicitado, "Comando executado", GrupoTerminal),
        new(AcoesAuditoria.ComandoCancelado, "Comando cancelado", GrupoTerminal),
        new(AcoesAuditoria.ComandoNegado, "Comando negado (sem permissão)", GrupoTerminal),

        new(AcoesAuditoria.SessaoRemotaSolicitada, "Acesso remoto solicitado", GrupoAcessoRemoto),
        new(AcoesAuditoria.SessaoRemotaAceita, "Acesso remoto aceito", GrupoAcessoRemoto),
        new(AcoesAuditoria.SessaoRemotaRecusada, "Acesso remoto recusado", GrupoAcessoRemoto),
        new(AcoesAuditoria.SessaoRemotaIniciadaSemAceite, "Acesso não assistido iniciado", GrupoAcessoRemoto),
        new(AcoesAuditoria.SessaoRemotaControleRetirado, "Controle retirado (só ver)", GrupoAcessoRemoto),
        new(AcoesAuditoria.SessaoRemotaEncerrada, "Acesso remoto encerrado", GrupoAcessoRemoto),

        new(AcoesAuditoria.ProcessoEncerrado, "Processo encerrado", GrupoGerenciamento),
        new(AcoesAuditoria.ServicoIniciado, "Serviço iniciado", GrupoGerenciamento),
        new(AcoesAuditoria.ServicoParado, "Serviço parado", GrupoGerenciamento),
        new(AcoesAuditoria.ServicoReiniciado, "Serviço reiniciado", GrupoGerenciamento),
        new(AcoesAuditoria.AcaoGerenciamentoFalhou, "Ação em processo/serviço não realizada", GrupoGerenciamento),
        new(AcoesAuditoria.GerenciamentoNegado, "Ação em processo/serviço negada (sem permissão)", GrupoGerenciamento),

        new(AcoesAuditoria.ArquivoBaixado, "Arquivo baixado do computador", GrupoArquivos),
        new(AcoesAuditoria.ArquivoEnviado, "Arquivo enviado ao computador", GrupoArquivos),
        new(AcoesAuditoria.TransferenciaFalhou, "Transferência de arquivo não concluída", GrupoArquivos),
        new(AcoesAuditoria.TransferenciaNegada, "Transferência de arquivo negada (sem permissão)", GrupoArquivos),

        new(AcoesAuditoria.AlertaAberto, "Alerta aberto", GrupoAlertas),
        new(AcoesAuditoria.AlertaResolvido, "Alerta resolvido", GrupoAlertas),
        new(AcoesAuditoria.RegraAlertaAlterada, "Regra de alerta alterada", GrupoAlertas),
        new(AcoesAuditoria.ServicoMonitoradoAdicionado, "Serviço passou a ser monitorado", GrupoAlertas),
        new(AcoesAuditoria.ServicoMonitoradoRemovido, "Serviço deixou de ser monitorado", GrupoAlertas),

        new(AcoesAuditoria.PermissaoTerminalConcedida, "Permissão de terminal concedida", GrupoPermissoes),
        new(AcoesAuditoria.PermissaoTerminalRevogada, "Permissão de terminal retirada", GrupoPermissoes),
        new(AcoesAuditoria.PermissaoAcessoNaoAssistidoConcedida, "Permissão de acesso não assistido concedida", GrupoPermissoes),
        new(AcoesAuditoria.PermissaoAcessoNaoAssistidoRevogada, "Permissão de acesso não assistido retirada", GrupoPermissoes),
        new(AcoesAuditoria.PermissaoGerenciamentoConcedida, "Permissão de gerenciamento concedida", GrupoPermissoes),
        new(AcoesAuditoria.PermissaoGerenciamentoRevogada, "Permissão de gerenciamento retirada", GrupoPermissoes),
        new(AcoesAuditoria.PermissaoTransferenciaConcedida, "Permissão de transferência de arquivos concedida", GrupoPermissoes),
        new(AcoesAuditoria.PermissaoTransferenciaRevogada, "Permissão de transferência de arquivos retirada", GrupoPermissoes),

        new(AcoesAuditoria.AuditoriaExportada, "Auditoria exportada (CSV)", GrupoAuditoria),
    ];

    private static readonly Dictionary<string, AcaoAuditoria> PorCodigo = Acoes.ToDictionary(a => a.Codigo);

    /// <summary>Grupos na ordem do filtro.</summary>
    public static IReadOnlyList<string> Grupos { get; } = Acoes.Select(a => a.Grupo).Distinct().ToList();

    public static bool Existe(string codigo) => PorCodigo.ContainsKey(codigo);

    public static bool GrupoExiste(string grupo) => Grupos.Contains(grupo);

    /// <summary>Rótulo da ação; o próprio código quando ela não está no catálogo (registros antigos, por exemplo).</summary>
    public static string Rotulo(string codigo) => PorCodigo.TryGetValue(codigo, out var acao) ? acao.Rotulo : codigo;

    public static string[] CodigosDoGrupo(string grupo) => Acoes.Where(a => a.Grupo == grupo).Select(a => a.Codigo).ToArray();
}
