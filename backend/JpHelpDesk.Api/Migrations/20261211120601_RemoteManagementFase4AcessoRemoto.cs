using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JpHelpDesk.Api.Migrations
{
    /// <inheritdoc />
    public partial class RemoteManagementFase4AcessoRemoto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SessoesRemotas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DispositivoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UsuarioId = table.Column<int>(type: "int", nullable: false),
                    Modo = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Motivo = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    UsuarioLocal = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Mensagem = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ConexaoAgenteId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ConexaoTecnicoId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    SolicitadaEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    AceitaEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    IniciadaEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EncerradaEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    EncerradaPorId = table.Column<int>(type: "int", nullable: true),
                    Ip = table.Column<string>(type: "nvarchar(45)", maxLength: 45, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SessoesRemotas", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SessoesRemotas_Dispositivos_DispositivoId",
                        column: x => x.DispositivoId,
                        principalTable: "Dispositivos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SessoesRemotas_Usuarios_EncerradaPorId",
                        column: x => x.EncerradaPorId,
                        principalTable: "Usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SessoesRemotas_Usuarios_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "Usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SessoesRemotas_ConexaoAgenteId",
                table: "SessoesRemotas",
                column: "ConexaoAgenteId");

            migrationBuilder.CreateIndex(
                name: "IX_SessoesRemotas_ConexaoTecnicoId",
                table: "SessoesRemotas",
                column: "ConexaoTecnicoId");

            migrationBuilder.CreateIndex(
                name: "IX_SessoesRemotas_DispositivoId_EmAndamento",
                table: "SessoesRemotas",
                column: "DispositivoId",
                unique: true,
                filter: "[Status] IN ('SOLICITADA', 'AGUARDANDO_ACEITE', 'CONECTANDO', 'ATIVA')");

            migrationBuilder.CreateIndex(
                name: "IX_SessoesRemotas_DispositivoId_SolicitadaEm",
                table: "SessoesRemotas",
                columns: new[] { "DispositivoId", "SolicitadaEm" });

            migrationBuilder.CreateIndex(
                name: "IX_SessoesRemotas_EncerradaPorId",
                table: "SessoesRemotas",
                column: "EncerradaPorId");

            migrationBuilder.CreateIndex(
                name: "IX_SessoesRemotas_UsuarioId",
                table: "SessoesRemotas",
                column: "UsuarioId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SessoesRemotas");
        }
    }
}
