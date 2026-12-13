using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace JpHelpDesk.Api.Migrations
{
    /// <inheritdoc />
    public partial class RemoteManagementFase5Alertas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Sistema",
                table: "Usuarios",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "DispositivoId",
                table: "Chamados",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Alertas",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DispositivoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Tipo = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Chave = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Descricao = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    AbertoEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ResolvidoEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Resolucao = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    ChamadoId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Alertas", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Alertas_Chamados_ChamadoId",
                        column: x => x.ChamadoId,
                        principalTable: "Chamados",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Alertas_Dispositivos_DispositivoId",
                        column: x => x.DispositivoId,
                        principalTable: "Dispositivos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RegrasAlerta",
                columns: table => new
                {
                    Tipo = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Ativa = table.Column<bool>(type: "bit", nullable: false),
                    LimitePercentual = table.Column<int>(type: "int", nullable: true),
                    DuracaoMinutos = table.Column<int>(type: "int", nullable: false),
                    AtualizadaEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    AtualizadaPorId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegrasAlerta", x => x.Tipo);
                    table.ForeignKey(
                        name: "FK_RegrasAlerta_Usuarios_AtualizadaPorId",
                        column: x => x.AtualizadaPorId,
                        principalTable: "Usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ServicosMonitorados",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DispositivoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Nome = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    NomeExibicao = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    CriadoEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CriadoPorId = table.Column<int>(type: "int", nullable: false),
                    UltimoEstado = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    VerificadoEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ParadoDesde = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServicosMonitorados", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ServicosMonitorados_Dispositivos_DispositivoId",
                        column: x => x.DispositivoId,
                        principalTable: "Dispositivos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ServicosMonitorados_Usuarios_CriadoPorId",
                        column: x => x.CriadoPorId,
                        principalTable: "Usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "RegrasAlerta",
                columns: new[] { "Tipo", "Ativa", "AtualizadaEm", "AtualizadaPorId", "DuracaoMinutos", "LimitePercentual" },
                values: new object[,]
                {
                    { "CPU", true, null, null, 10, 90 },
                    { "DISCO", true, null, null, 10, 90 },
                    { "MEMORIA", true, null, null, 10, 90 },
                    { "OFFLINE", true, null, null, 10, null },
                    { "SERVICO", true, null, null, 3, null }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Chamados_DispositivoId",
                table: "Chamados",
                column: "DispositivoId");

            migrationBuilder.CreateIndex(
                name: "IX_Alertas_Aberto",
                table: "Alertas",
                columns: new[] { "DispositivoId", "Tipo", "Chave" },
                unique: true,
                filter: "[ResolvidoEm] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Alertas_ChamadoId",
                table: "Alertas",
                column: "ChamadoId");

            migrationBuilder.CreateIndex(
                name: "IX_Alertas_ResolvidoEm_AbertoEm",
                table: "Alertas",
                columns: new[] { "ResolvidoEm", "AbertoEm" });

            migrationBuilder.CreateIndex(
                name: "IX_RegrasAlerta_AtualizadaPorId",
                table: "RegrasAlerta",
                column: "AtualizadaPorId");

            migrationBuilder.CreateIndex(
                name: "IX_ServicosMonitorados_CriadoPorId",
                table: "ServicosMonitorados",
                column: "CriadoPorId");

            migrationBuilder.CreateIndex(
                name: "IX_ServicosMonitorados_DispositivoId_Nome",
                table: "ServicosMonitorados",
                columns: new[] { "DispositivoId", "Nome" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Chamados_Dispositivos_DispositivoId",
                table: "Chamados",
                column: "DispositivoId",
                principalTable: "Dispositivos",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Chamados_Dispositivos_DispositivoId",
                table: "Chamados");

            migrationBuilder.DropTable(
                name: "Alertas");

            migrationBuilder.DropTable(
                name: "RegrasAlerta");

            migrationBuilder.DropTable(
                name: "ServicosMonitorados");

            migrationBuilder.DropIndex(
                name: "IX_Chamados_DispositivoId",
                table: "Chamados");

            migrationBuilder.DropColumn(
                name: "Sistema",
                table: "Usuarios");

            migrationBuilder.DropColumn(
                name: "DispositivoId",
                table: "Chamados");
        }
    }
}
