using JpHelpDesk.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace JpHelpDesk.Api.Configurations;

public class TokenRegistroAgenteConfiguration : IEntityTypeConfiguration<TokenRegistroAgente>
{
    public void Configure(EntityTypeBuilder<TokenRegistroAgente> builder)
    {
        builder.ToTable("TokensRegistroAgente");

        builder.HasKey(t => t.Id);

        builder.Property(t => t.Descricao).IsRequired().HasMaxLength(100);
        builder.Property(t => t.HashToken).IsRequired().HasMaxLength(64).IsFixedLength();
        builder.Property(t => t.Prefixo).IsRequired().HasMaxLength(12);

        builder.HasOne(t => t.CriadoPor)
            .WithMany()
            .HasForeignKey(t => t.CriadoPorId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(t => t.HashToken).IsUnique();
    }
}
