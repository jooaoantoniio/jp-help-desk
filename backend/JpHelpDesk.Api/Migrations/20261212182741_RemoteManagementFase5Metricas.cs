using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JpHelpDesk.Api.Migrations
{
    /// <inheritdoc />
    public partial class RemoteManagementFase5Metricas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AmostrasMetricas",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DispositivoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ColetadaEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CpuPercentual = table.Column<double>(type: "float", nullable: false),
                    MemoriaPercentual = table.Column<double>(type: "float", nullable: false),
                    DiscoPercentual = table.Column<double>(type: "float", nullable: true),
                    DiscoUnidade = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AmostrasMetricas", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AmostrasMetricas_Dispositivos_DispositivoId",
                        column: x => x.DispositivoId,
                        principalTable: "Dispositivos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AmostrasMetricas_ColetadaEm",
                table: "AmostrasMetricas",
                column: "ColetadaEm");

            migrationBuilder.CreateIndex(
                name: "IX_AmostrasMetricas_DispositivoId_ColetadaEm",
                table: "AmostrasMetricas",
                columns: new[] { "DispositivoId", "ColetadaEm" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AmostrasMetricas");
        }
    }
}
