using JpHelpDesk.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace JpHelpDesk.Api.Configurations;

public class ServicoMonitoradoConfiguration : IEntityTypeConfiguration<ServicoMonitorado>
{
    public void Configure(EntityTypeBuilder<ServicoMonitorado> builder)
    {
        builder.ToTable("ServicosMonitorados");

        builder.HasKey(s => s.Id);

        builder.Property(s => s.Nome).IsRequired().HasMaxLength(LimitesAlertasBanco.Nome);
        builder.Property(s => s.NomeExibicao).IsRequired().HasMaxLength(LimitesAlertasBanco.Nome);
        builder.Property(s => s.UltimoEstado).HasMaxLength(20);

        builder.HasOne(s => s.Dispositivo)
            .WithMany()
            .HasForeignKey(s => s.DispositivoId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(s => s.CriadoPor)
            .WithMany()
            .HasForeignKey(s => s.CriadoPorId)
            .OnDelete(DeleteBehavior.Restrict);

        // O Windows não diferencia maiúsculas no nome do serviço; o collation padrão do SQL Server também não.
        builder.HasIndex(s => new { s.DispositivoId, s.Nome }).IsUnique();
    }
}
