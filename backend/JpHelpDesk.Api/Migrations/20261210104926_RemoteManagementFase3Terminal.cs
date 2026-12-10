using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JpHelpDesk.Api.Migrations
{
    /// <inheritdoc />
    public partial class RemoteManagementFase3Terminal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "TerminalRemoto",
                table: "Usuarios",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "TerminalRemotoHabilitado",
                table: "Dispositivos",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ComandosRemotos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DispositivoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UsuarioId = table.Column<int>(type: "int", nullable: false),
                    Shell = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Comando = table.Column<string>(type: "nvarchar(max)", maxLength: 8000, nullable: false),
                    Motivo = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    TimeoutSegundos = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CodigoSaida = table.Column<int>(type: "int", nullable: true),
                    Mensagem = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CaracteresSaida = table.Column<int>(type: "int", nullable: false),
                    SaidaTruncada = table.Column<bool>(type: "bit", nullable: false),
                    ConexaoId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    SolicitadoEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    IniciadoEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FinalizadoEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CanceladoPorId = table.Column<int>(type: "int", nullable: true),
                    CancelamentoSolicitadoEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Ip = table.Column<string>(type: "nvarchar(45)", maxLength: 45, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComandosRemotos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ComandosRemotos_Dispositivos_DispositivoId",
                        column: x => x.DispositivoId,
                        principalTable: "Dispositivos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ComandosRemotos_Usuarios_CanceladoPorId",
                        column: x => x.CanceladoPorId,
                        principalTable: "Usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ComandosRemotos_Usuarios_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "Usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SaidasComando",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ComandoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Sequencia = table.Column<int>(type: "int", nullable: false),
                    Fluxo = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Texto = table.Column<string>(type: "nvarchar(max)", maxLength: 8000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SaidasComando", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SaidasComando_ComandosRemotos_ComandoId",
                        column: x => x.ComandoId,
                        principalTable: "ComandosRemotos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ComandosRemotos_CanceladoPorId",
                table: "ComandosRemotos",
                column: "CanceladoPorId");

            migrationBuilder.CreateIndex(
                name: "IX_ComandosRemotos_ConexaoId",
                table: "ComandosRemotos",
                column: "ConexaoId");

            migrationBuilder.CreateIndex(
                name: "IX_ComandosRemotos_DispositivoId_EmAndamento",
                table: "ComandosRemotos",
                column: "DispositivoId",
                unique: true,
                filter: "[Status] IN ('PENDENTE', 'EXECUTANDO')");

            migrationBuilder.CreateIndex(
                name: "IX_ComandosRemotos_DispositivoId_SolicitadoEm",
                table: "ComandosRemotos",
                columns: new[] { "DispositivoId", "SolicitadoEm" });

            migrationBuilder.CreateIndex(
                name: "IX_ComandosRemotos_UsuarioId",
                table: "ComandosRemotos",
                column: "UsuarioId");

            migrationBuilder.CreateIndex(
                name: "IX_SaidasComando_ComandoId_Sequencia",
                table: "SaidasComando",
                columns: new[] { "ComandoId", "Sequencia" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SaidasComando");

            migrationBuilder.DropTable(
                name: "ComandosRemotos");

            migrationBuilder.DropColumn(
                name: "TerminalRemoto",
                table: "Usuarios");

            migrationBuilder.DropColumn(
                name: "TerminalRemotoHabilitado",
                table: "Dispositivos");
        }
    }
}
