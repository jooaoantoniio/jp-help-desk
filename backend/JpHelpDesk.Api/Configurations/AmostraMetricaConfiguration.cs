using JpHelpDesk.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace JpHelpDesk.Api.Configurations;

public class AmostraMetricaConfiguration : IEntityTypeConfiguration<AmostraMetrica>
{
    public void Configure(EntityTypeBuilder<AmostraMetrica> builder)
    {
        builder.ToTable("AmostrasMetricas");

        builder.HasKey(a => a.Id);

        builder.Property(a => a.DiscoUnidade).HasMaxLength(2);

        builder.HasOne(a => a.Dispositivo)
            .WithMany()
            .HasForeignKey(a => a.DispositivoId)
            .OnDelete(DeleteBehavior.Cascade);

        // O gráfico lê por dispositivo e período; a última amostra também sai deste índice.
        builder.HasIndex(a => new { a.DispositivoId, a.ColetadaEm });

        // A limpeza apaga por data, de todos os dispositivos.
        builder.HasIndex(a => a.ColetadaEm);
    }
}
