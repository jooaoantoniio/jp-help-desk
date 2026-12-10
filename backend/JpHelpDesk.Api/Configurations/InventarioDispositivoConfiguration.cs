using JpHelpDesk.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace JpHelpDesk.Api.Configurations;

public class InventarioDispositivoConfiguration : IEntityTypeConfiguration<InventarioDispositivo>
{
    public void Configure(EntityTypeBuilder<InventarioDispositivo> builder)
    {
        builder.ToTable("InventariosDispositivo");

        builder.HasKey(i => i.DispositivoId);

        builder.HasOne(i => i.Dispositivo)
            .WithOne()
            .HasForeignKey<InventarioDispositivo>(i => i.DispositivoId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(i => i.Fabricante).HasMaxLength(255);
        builder.Property(i => i.Modelo).HasMaxLength(255);
        builder.Property(i => i.NumeroSerie).HasMaxLength(100);
        builder.Property(i => i.Processador).HasMaxLength(255);

        builder.OwnsMany(i => i.Sessoes, s =>
        {
            s.ToTable("SessoesInventario");
            s.WithOwner().HasForeignKey("DispositivoId");
            s.Property<int>("Id");
            s.HasKey("Id");
            s.Property(x => x.Usuario).IsRequired().HasMaxLength(100);
            s.Property(x => x.TipoSessao).IsRequired().HasMaxLength(20);
        });

        builder.OwnsMany(i => i.Discos, d =>
        {
            d.ToTable("DiscosInventario");
            d.WithOwner().HasForeignKey("DispositivoId");
            d.Property<int>("Id");
            d.HasKey("Id");
            d.Property(x => x.Modelo).IsRequired().HasMaxLength(255);
            d.Property(x => x.TipoMidia).HasMaxLength(10);
            d.Property(x => x.Barramento).HasMaxLength(100);
        });

        builder.OwnsMany(i => i.Volumes, v =>
        {
            v.ToTable("VolumesInventario");
            v.WithOwner().HasForeignKey("DispositivoId");
            v.Property<int>("Id");
            v.HasKey("Id");
            v.Property(x => x.Letra).IsRequired().HasMaxLength(10);
            v.Property(x => x.Rotulo).HasMaxLength(100);
            v.Property(x => x.SistemaArquivos).HasMaxLength(100);
        });

        builder.OwnsMany(i => i.Redes, r =>
        {
            r.ToTable("RedesInventario");
            r.WithOwner().HasForeignKey("DispositivoId");
            r.Property<int>("Id");
            r.HasKey("Id");
            r.Property(x => x.Nome).IsRequired().HasMaxLength(255);
            r.Property(x => x.Descricao).IsRequired().HasMaxLength(255);
            r.Property(x => x.Mac).HasMaxLength(17);
            // Até 16 endereços de até 45 caracteres por lista, em JSON.
            r.Property(x => x.Ipv4).HasMaxLength(1000);
            r.Property(x => x.Ipv6).HasMaxLength(1000);
            r.Property(x => x.Gateways).HasMaxLength(1000);
        });

        builder.OwnsMany(i => i.Softwares, s =>
        {
            s.ToTable("SoftwaresInventario");
            s.WithOwner().HasForeignKey("DispositivoId");
            s.Property<int>("Id");
            s.HasKey("Id");
            s.Property(x => x.Nome).IsRequired().HasMaxLength(255);
            s.Property(x => x.Versao).HasMaxLength(100);
            s.Property(x => x.Fabricante).HasMaxLength(255);
            s.Property(x => x.Escopo).IsRequired().HasMaxLength(20);
            s.Property(x => x.Arquitetura).HasMaxLength(10);
            // Base para "quais computadores têm o programa X" (busca futura).
            s.HasIndex(x => x.Nome);
        });
    }
}
