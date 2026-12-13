using JpHelpDesk.Api.Models;
using JpHelpDesk.Api.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace JpHelpDesk.Api.Configurations;

public class RegraAlertaConfiguration : IEntityTypeConfiguration<RegraAlerta>
{
    public void Configure(EntityTypeBuilder<RegraAlerta> builder)
    {
        builder.ToTable("RegrasAlerta");

        builder.HasKey(r => r.Tipo);

        builder.HasOne(r => r.AtualizadaPor)
            .WithMany()
            .HasForeignKey(r => r.AtualizadaPorId)
            .OnDelete(DeleteBehavior.Restrict);

        // Valores padrão (ADR-020, parte 5d): ligadas desde a instalação; o ADMIN ajusta na tela de alertas.
        builder.HasData(
            new RegraAlerta { Tipo = TipoAlerta.Offline, Ativa = true, DuracaoMinutos = 10 },
            new RegraAlerta { Tipo = TipoAlerta.Cpu, Ativa = true, LimitePercentual = 90, DuracaoMinutos = 10 },
            new RegraAlerta { Tipo = TipoAlerta.Memoria, Ativa = true, LimitePercentual = 90, DuracaoMinutos = 10 },
            new RegraAlerta { Tipo = TipoAlerta.Disco, Ativa = true, LimitePercentual = 90, DuracaoMinutos = 10 },
            new RegraAlerta { Tipo = TipoAlerta.Servico, Ativa = true, DuracaoMinutos = 3 });
    }
}
