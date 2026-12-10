using JpHelpDesk.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace JpHelpDesk.Api.Configurations;

public class ComandoRemotoConfiguration : IEntityTypeConfiguration<ComandoRemoto>
{
    /// <summary>Filtro do índice "um comando por vez": PENDENTE ou EXECUTANDO.</summary>
    public const string FiltroEmAndamento = "[Status] IN ('PENDENTE', 'EXECUTANDO')";

    public void Configure(EntityTypeBuilder<ComandoRemoto> builder)
    {
        builder.ToTable("ComandosRemotos");

        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();

        builder.Property(c => c.Comando).IsRequired().HasMaxLength(LimitesComando.MaximoCaracteresComando);
        builder.Property(c => c.Motivo).IsRequired().HasMaxLength(LimitesComando.MaximoCaracteresMotivo);
        builder.Property(c => c.Mensagem).HasMaxLength(500);
        builder.Property(c => c.ConexaoId).HasMaxLength(100);
        builder.Property(c => c.Ip).HasMaxLength(45);

        builder.HasOne(c => c.Dispositivo)
            .WithMany()
            .HasForeignKey(c => c.DispositivoId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(c => c.Usuario)
            .WithMany()
            .HasForeignKey(c => c.UsuarioId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(c => c.CanceladoPor)
            .WithMany()
            .HasForeignKey(c => c.CanceladoPorId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(c => c.Saidas)
            .WithOne()
            .HasForeignKey(s => s.ComandoId)
            .OnDelete(DeleteBehavior.Cascade);

        // Um comando por vez em cada dispositivo — garantido pelo banco, não só pelo código
        // (dois técnicos clicando "Executar" ao mesmo tempo: o segundo recebe 409).
        builder.HasIndex(c => c.DispositivoId)
            .IsUnique()
            .HasFilter(FiltroEmAndamento)
            .HasDatabaseName("IX_ComandosRemotos_DispositivoId_EmAndamento");

        builder.HasIndex(c => new { c.DispositivoId, c.SolicitadoEm });
        builder.HasIndex(c => c.ConexaoId);
    }
}

public class SaidaComandoConfiguration : IEntityTypeConfiguration<SaidaComando>
{
    public void Configure(EntityTypeBuilder<SaidaComando> builder)
    {
        builder.ToTable("SaidasComando");

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Texto).IsRequired().HasMaxLength(LimitesComando.MaximoCaracteresPorTrecho);

        // Trecho repetido (reenvio) é ignorado; também é a ordem de leitura.
        builder.HasIndex(s => new { s.ComandoId, s.Sequencia }).IsUnique();
    }
}
