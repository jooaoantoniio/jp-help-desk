using JpHelpDesk.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace JpHelpDesk.Api.Configurations;

public class AlertaConfiguration : IEntityTypeConfiguration<Alerta>
{
    public void Configure(EntityTypeBuilder<Alerta> builder)
    {
        builder.ToTable("Alertas");

        builder.HasKey(a => a.Id);

        builder.Property(a => a.Chave).IsRequired().HasMaxLength(LimitesAlertasBanco.Nome);
        builder.Property(a => a.Descricao).IsRequired().HasMaxLength(500);
        builder.Property(a => a.Resolucao).HasMaxLength(300);

        builder.HasOne(a => a.Dispositivo)
            .WithMany()
            .HasForeignKey(a => a.DispositivoId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(a => a.Chamado)
            .WithMany()
            .HasForeignKey(a => a.ChamadoId)
            .OnDelete(DeleteBehavior.Restrict);

        // No máximo um alerta aberto por situação: duas avaliações concorrentes não abrem dois chamados.
        builder.HasIndex(a => new { a.DispositivoId, a.Tipo, a.Chave })
            .IsUnique()
            .HasFilter("[ResolvidoEm] IS NULL")
            .HasDatabaseName("IX_Alertas_Aberto");

        // Painel: abertos e resolvidos mais recentes.
        builder.HasIndex(a => new { a.ResolvidoEm, a.AbertoEm });
    }
}

/// <summary>Tamanhos de coluna compartilhados.</summary>
internal static class LimitesAlertasBanco
{
    /// <summary>Nome de serviço (mesmo limite da 5a).</summary>
    public const int Nome = LimitesGerenciamento.MaximoCaracteresNome;
}
