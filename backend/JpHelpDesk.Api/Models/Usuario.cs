using JpHelpDesk.Api.Models.Enums;

namespace JpHelpDesk.Api.Models;

public class Usuario
{
    public int Id { get; set; }
    public string Nome { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string SenhaHash { get; set; } = string.Empty;
    public PerfilUsuario Perfil { get; set; }
    public bool Ativo { get; set; } = true;

    /// <summary>
    /// Permissão "Terminal remoto" (Remote Management, Fase 3): concedida por um ADMIN, individualmente,
    /// a ADMIN ou TECNICO. Desligada por padrão; o perfil sozinho não libera o terminal.
    /// </summary>
    public bool TerminalRemoto { get; set; }

    /// <summary>
    /// Permissão "Acesso não assistido" (Remote Management, Fase 4 — ADR-018): ver e controlar sem a pergunta ao
    /// usuário da máquina, só em computadores com a trava local liberada. Concedida por um ADMIN, individualmente,
    /// a ADMIN ou TECNICO; desligada por padrão.
    /// </summary>
    public bool AcessoNaoAssistido { get; set; }

    /// <summary>
    /// Permissão "Gerenciamento remoto" (Remote Management, Fase 5 — ADR-020): encerrar processos e iniciar, parar ou
    /// reiniciar serviços, só em computadores com a trava local liberada. Concedida por um ADMIN, individualmente, a
    /// ADMIN ou TECNICO; desligada por padrão. Ver as listas não depende dela.
    /// </summary>
    public bool GerenciamentoRemoto { get; set; }

    /// <summary>
    /// Permissão "Transferência de arquivos" (Remote Management, Fase 5 — ADR-020): ver pastas, baixar e enviar
    /// arquivos (até 100 MB), só em computadores com a trava local liberada. Concedida por um ADMIN, individualmente, a
    /// ADMIN ou TECNICO; desligada por padrão.
    /// </summary>
    public bool TransferenciaArquivos { get; set; }

    /// <summary>
    /// Conta interna do sistema (ex.: "Monitoramento automático", que abre os chamados dos alertas da Fase 5d). Não
    /// entra no sistema, não aparece na lista de usuários e não pode ser editada.
    /// </summary>
    public bool Sistema { get; set; }

    public DateTimeOffset CriadoEm { get; set; }
    public DateTimeOffset? AtualizadoEm { get; set; }

    public ICollection<Chamado> ChamadosSolicitados { get; set; } = [];
    public ICollection<Chamado> ChamadosAtribuidos { get; set; } = [];
    public ICollection<HistoricoChamado> Historicos { get; set; } = [];
}
