using JpHelpDesk.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace JpHelpDesk.Api.Configurations;

public class EventoAuditoriaConfiguration : IEntityTypeConfiguration<EventoAuditoria>
{
    public void Configure(EntityTypeBuilder<EventoAuditoria> builder)
    {
        builder.ToTable("EventosAuditoria");

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Acao).IsRequired().HasMaxLength(50);
        builder.Property(e => e.Detalhes).IsRequired().HasMaxLength(1000);
        builder.Property(e => e.Ip).HasMaxLength(45);

        builder.HasOne(e => e.Usuario)
            .WithMany()
            .HasForeignKey(e => e.UsuarioId)
            .OnDelete(DeleteBehavior.Restrict);

        // Sem FK para Dispositivos de propósito: a auditoria sobrevive a qualquer limpeza de dispositivos.
        builder.HasIndex(e => new { e.DispositivoId, e.OcorridoEm });
        builder.HasIndex(e => e.OcorridoEm);
    }
}
