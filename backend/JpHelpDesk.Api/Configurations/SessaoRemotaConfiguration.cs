using JpHelpDesk.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace JpHelpDesk.Api.Configurations;

public class SessaoRemotaConfiguration : IEntityTypeConfiguration<SessaoRemota>
{
    /// <summary>Filtro do índice "uma sessão por vez".</summary>
    public const string FiltroEmAndamento = "[Status] IN ('SOLICITADA', 'AGUARDANDO_ACEITE', 'CONECTANDO', 'ATIVA')";

    public void Configure(EntityTypeBuilder<SessaoRemota> builder)
    {
        builder.ToTable("SessoesRemotas");

        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();

        builder.Property(s => s.Motivo).IsRequired().HasMaxLength(LimitesSessaoRemota.MaximoCaracteresMotivo);
        builder.Property(s => s.UsuarioLocal).HasMaxLength(200);
        builder.Property(s => s.Mensagem).HasMaxLength(500);
        builder.Property(s => s.ConexaoAgenteId).HasMaxLength(100);
        builder.Property(s => s.ConexaoTecnicoId).HasMaxLength(100);
        builder.Property(s => s.Ip).HasMaxLength(45);

        builder.HasOne(s => s.Dispositivo)
            .WithMany()
            .HasForeignKey(s => s.DispositivoId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(s => s.Usuario)
            .WithMany()
            .HasForeignKey(s => s.UsuarioId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(s => s.EncerradaPor)
            .WithMany()
            .HasForeignKey(s => s.EncerradaPorId)
            .OnDelete(DeleteBehavior.Restrict);

        // Uma sessão por vez em cada computador — garantido pelo banco (dois técnicos pedindo no mesmo instante).
        builder.HasIndex(s => s.DispositivoId)
            .IsUnique()
            .HasFilter(FiltroEmAndamento)
            .HasDatabaseName("IX_SessoesRemotas_DispositivoId_EmAndamento");

        builder.HasIndex(s => new { s.DispositivoId, s.SolicitadaEm });
        builder.HasIndex(s => s.ConexaoAgenteId);
        builder.HasIndex(s => s.ConexaoTecnicoId);
    }
}
