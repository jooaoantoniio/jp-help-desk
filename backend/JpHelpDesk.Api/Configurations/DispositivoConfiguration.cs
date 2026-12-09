using JpHelpDesk.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace JpHelpDesk.Api.Configurations;

public class DispositivoConfiguration : IEntityTypeConfiguration<Dispositivo>
{
    public void Configure(EntityTypeBuilder<Dispositivo> builder)
    {
        builder.ToTable("Dispositivos");

        builder.HasKey(d => d.Id);
        // O GUID é gerado pela aplicação no registro (não pelo banco).
        builder.Property(d => d.Id).ValueGeneratedNever();

        builder.Property(d => d.Hostname).IsRequired().HasMaxLength(255);
        builder.Property(d => d.Dominio).HasMaxLength(255);
        builder.Property(d => d.SistemaOperacional).IsRequired().HasMaxLength(200);
        builder.Property(d => d.VersaoSistema).IsRequired().HasMaxLength(50);
        builder.Property(d => d.TipoInstalacao).IsRequired().HasMaxLength(30);
        builder.Property(d => d.Arquitetura).IsRequired().HasMaxLength(20);
        builder.Property(d => d.VersaoAgente).IsRequired().HasMaxLength(50);
        builder.Property(d => d.ChavePublica).IsRequired().HasMaxLength(200);
        builder.Property(d => d.ImpressaoDigitalChave).IsRequired().HasMaxLength(64).IsFixedLength();
        builder.Property(d => d.UltimoIp).HasMaxLength(45);

        builder.HasOne(d => d.TokenRegistro)
            .WithMany()
            .HasForeignKey(d => d.TokenRegistroId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(d => d.Hostname);
        builder.HasIndex(d => d.ImpressaoDigitalChave).IsUnique();
    }
}
