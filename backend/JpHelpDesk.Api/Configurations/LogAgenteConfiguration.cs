using JpHelpDesk.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace JpHelpDesk.Api.Configurations;

public class LogAgenteConfiguration : IEntityTypeConfiguration<LogAgente>
{
    public void Configure(EntityTypeBuilder<LogAgente> builder)
    {
        builder.ToTable("LogsAgente");

        builder.HasKey(l => l.Id);

        builder.Property(l => l.Nivel).IsRequired().HasMaxLength(20);
        builder.Property(l => l.Origem).IsRequired().HasMaxLength(200);
        builder.Property(l => l.Mensagem).IsRequired().HasMaxLength(2000);

        // Logs pertencem ao dispositivo (mesma lógica do histórico de chamados).
        builder.HasOne(l => l.Dispositivo)
            .WithMany()
            .HasForeignKey(l => l.DispositivoId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(l => new { l.DispositivoId, l.RecebidoEm });
    }
}
