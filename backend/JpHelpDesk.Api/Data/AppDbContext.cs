using JpHelpDesk.Api.Data.Converters;
using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace JpHelpDesk.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<Categoria> Categorias => Set<Categoria>();
    public DbSet<Chamado> Chamados => Set<Chamado>();
    public DbSet<HistoricoChamado> HistoricosChamado => Set<HistoricoChamado>();

    // Remote Management
    public DbSet<Dispositivo> Dispositivos => Set<Dispositivo>();
    public DbSet<TokenRegistroAgente> TokensRegistroAgente => Set<TokenRegistroAgente>();
    public DbSet<LogAgente> LogsAgente => Set<LogAgente>();
    public DbSet<EventoAuditoria> EventosAuditoria => Set<EventoAuditoria>();
    public DbSet<InventarioDispositivo> InventariosDispositivo => Set<InventarioDispositivo>();
    public DbSet<ComandoRemoto> ComandosRemotos => Set<ComandoRemoto>();
    public DbSet<SaidaComando> SaidasComando => Set<SaidaComando>();
    public DbSet<SessaoRemota> SessoesRemotas => Set<SessaoRemota>();
    public DbSet<AmostraMetrica> AmostrasMetricas => Set<AmostraMetrica>();
    public DbSet<RegraAlerta> RegrasAlerta => Set<RegraAlerta>();
    public DbSet<ServicoMonitorado> ServicosMonitorados => Set<ServicoMonitorado>();
    public DbSet<Alerta> Alertas => Set<Alerta>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Aplica todas as classes IEntityTypeConfiguration<T> da pasta Configurations.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Todos os enums são gravados como texto UPPER_SNAKE_CASE.
        configurationBuilder.Properties<PerfilUsuario>()
            .HaveConversion<UpperSnakeCaseEnumConverter<PerfilUsuario>>().HaveMaxLength(20);
        configurationBuilder.Properties<StatusChamado>()
            .HaveConversion<UpperSnakeCaseEnumConverter<StatusChamado>>().HaveMaxLength(30);
        configurationBuilder.Properties<PrioridadeChamado>()
            .HaveConversion<UpperSnakeCaseEnumConverter<PrioridadeChamado>>().HaveMaxLength(20);
        configurationBuilder.Properties<TipoHistorico>()
            .HaveConversion<UpperSnakeCaseEnumConverter<TipoHistorico>>().HaveMaxLength(30);
        configurationBuilder.Properties<ShellComando>()
            .HaveConversion<UpperSnakeCaseEnumConverter<ShellComando>>().HaveMaxLength(20);
        configurationBuilder.Properties<StatusComando>()
            .HaveConversion<UpperSnakeCaseEnumConverter<StatusComando>>().HaveMaxLength(20);
        configurationBuilder.Properties<FluxoSaida>()
            .HaveConversion<UpperSnakeCaseEnumConverter<FluxoSaida>>().HaveMaxLength(10);
        configurationBuilder.Properties<ModoSessaoRemota>()
            .HaveConversion<UpperSnakeCaseEnumConverter<ModoSessaoRemota>>().HaveMaxLength(20);
        configurationBuilder.Properties<StatusSessaoRemota>()
            .HaveConversion<UpperSnakeCaseEnumConverter<StatusSessaoRemota>>().HaveMaxLength(20);
        configurationBuilder.Properties<TipoAlerta>()
            .HaveConversion<UpperSnakeCaseEnumConverter<TipoAlerta>>().HaveMaxLength(20);
    }
}
