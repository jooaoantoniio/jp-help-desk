using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JpHelpDesk.Api.Migrations
{
    /// <inheritdoc />
    public partial class RemoteManagementFase1 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EventosAuditoria",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Acao = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UsuarioId = table.Column<int>(type: "int", nullable: true),
                    DispositivoId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Detalhes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Ip = table.Column<string>(type: "nvarchar(45)", maxLength: 45, nullable: true),
                    OcorridoEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EventosAuditoria", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EventosAuditoria_Usuarios_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "Usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TokensRegistroAgente",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Descricao = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    HashToken = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    Prefixo = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: false),
                    UsosMaximos = table.Column<int>(type: "int", nullable: false),
                    Usos = table.Column<int>(type: "int", nullable: false),
                    CriadoEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiraEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RevogadoEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CriadoPorId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TokensRegistroAgente", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TokensRegistroAgente_Usuarios_CriadoPorId",
                        column: x => x.CriadoPorId,
                        principalTable: "Usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Dispositivos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Hostname = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Dominio = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    SistemaOperacional = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    VersaoSistema = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    TipoInstalacao = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Arquitetura = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    VersaoAgente = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ChavePublica = table.Column<byte[]>(type: "varbinary(200)", maxLength: 200, nullable: false),
                    ImpressaoDigitalChave = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    RegistradoEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UltimoContatoEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UltimoIp = table.Column<string>(type: "nvarchar(45)", maxLength: 45, nullable: true),
                    Ativo = table.Column<bool>(type: "bit", nullable: false),
                    RevogadoEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    TokenRegistroId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Dispositivos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Dispositivos_TokensRegistroAgente_TokenRegistroId",
                        column: x => x.TokenRegistroId,
                        principalTable: "TokensRegistroAgente",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LogsAgente",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DispositivoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Nivel = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Origem = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Mensagem = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    OcorridoEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecebidoEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LogsAgente", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LogsAgente_Dispositivos_DispositivoId",
                        column: x => x.DispositivoId,
                        principalTable: "Dispositivos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Dispositivos_Hostname",
                table: "Dispositivos",
                column: "Hostname");

            migrationBuilder.CreateIndex(
                name: "IX_Dispositivos_ImpressaoDigitalChave",
                table: "Dispositivos",
                column: "ImpressaoDigitalChave",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Dispositivos_TokenRegistroId",
                table: "Dispositivos",
                column: "TokenRegistroId");

            migrationBuilder.CreateIndex(
                name: "IX_EventosAuditoria_DispositivoId_OcorridoEm",
                table: "EventosAuditoria",
                columns: new[] { "DispositivoId", "OcorridoEm" });

            migrationBuilder.CreateIndex(
                name: "IX_EventosAuditoria_OcorridoEm",
                table: "EventosAuditoria",
                column: "OcorridoEm");

            migrationBuilder.CreateIndex(
                name: "IX_EventosAuditoria_UsuarioId",
                table: "EventosAuditoria",
                column: "UsuarioId");

            migrationBuilder.CreateIndex(
                name: "IX_LogsAgente_DispositivoId_RecebidoEm",
                table: "LogsAgente",
                columns: new[] { "DispositivoId", "RecebidoEm" });

            migrationBuilder.CreateIndex(
                name: "IX_TokensRegistroAgente_CriadoPorId",
                table: "TokensRegistroAgente",
                column: "CriadoPorId");

            migrationBuilder.CreateIndex(
                name: "IX_TokensRegistroAgente_HashToken",
                table: "TokensRegistroAgente",
                column: "HashToken",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EventosAuditoria");

            migrationBuilder.DropTable(
                name: "LogsAgente");

            migrationBuilder.DropTable(
                name: "Dispositivos");

            migrationBuilder.DropTable(
                name: "TokensRegistroAgente");
        }
    }
}
