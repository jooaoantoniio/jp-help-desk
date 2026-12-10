using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JpHelpDesk.Api.Migrations
{
    /// <inheritdoc />
    public partial class RemoteManagementFase2Inventario : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "InventariosDispositivo",
                columns: table => new
                {
                    DispositivoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ColetadoEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecebidoEm = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Fabricante = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    Modelo = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    NumeroSerie = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Processador = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    NucleosFisicos = table.Column<int>(type: "int", nullable: true),
                    ProcessadoresLogicos = table.Column<int>(type: "int", nullable: true),
                    MemoriaTotalBytes = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventariosDispositivo", x => x.DispositivoId);
                    table.ForeignKey(
                        name: "FK_InventariosDispositivo_Dispositivos_DispositivoId",
                        column: x => x.DispositivoId,
                        principalTable: "Dispositivos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DiscosInventario",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Modelo = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    TamanhoBytes = table.Column<long>(type: "bigint", nullable: false),
                    TipoMidia = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    Barramento = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DispositivoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DiscosInventario", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DiscosInventario_InventariosDispositivo_DispositivoId",
                        column: x => x.DispositivoId,
                        principalTable: "InventariosDispositivo",
                        principalColumn: "DispositivoId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RedesInventario",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Nome = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Descricao = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Mac = table.Column<string>(type: "nvarchar(17)", maxLength: 17, nullable: true),
                    Ipv4 = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Ipv6 = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Gateways = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    VelocidadeMbps = table.Column<long>(type: "bigint", nullable: true),
                    DispositivoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RedesInventario", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RedesInventario_InventariosDispositivo_DispositivoId",
                        column: x => x.DispositivoId,
                        principalTable: "InventariosDispositivo",
                        principalColumn: "DispositivoId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SessoesInventario",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Usuario = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    TipoSessao = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Ativa = table.Column<bool>(type: "bit", nullable: false),
                    DispositivoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SessoesInventario", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SessoesInventario_InventariosDispositivo_DispositivoId",
                        column: x => x.DispositivoId,
                        principalTable: "InventariosDispositivo",
                        principalColumn: "DispositivoId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SoftwaresInventario",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Nome = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Versao = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Fabricante = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    InstaladoEm = table.Column<DateOnly>(type: "date", nullable: true),
                    Escopo = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Arquitetura = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    DispositivoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SoftwaresInventario", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SoftwaresInventario_InventariosDispositivo_DispositivoId",
                        column: x => x.DispositivoId,
                        principalTable: "InventariosDispositivo",
                        principalColumn: "DispositivoId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VolumesInventario",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Letra = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Rotulo = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    SistemaArquivos = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    TamanhoBytes = table.Column<long>(type: "bigint", nullable: false),
                    LivreBytes = table.Column<long>(type: "bigint", nullable: false),
                    DispositivoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VolumesInventario", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VolumesInventario_InventariosDispositivo_DispositivoId",
                        column: x => x.DispositivoId,
                        principalTable: "InventariosDispositivo",
                        principalColumn: "DispositivoId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DiscosInventario_DispositivoId",
                table: "DiscosInventario",
                column: "DispositivoId");

            migrationBuilder.CreateIndex(
                name: "IX_RedesInventario_DispositivoId",
                table: "RedesInventario",
                column: "DispositivoId");

            migrationBuilder.CreateIndex(
                name: "IX_SessoesInventario_DispositivoId",
                table: "SessoesInventario",
                column: "DispositivoId");

            migrationBuilder.CreateIndex(
                name: "IX_SoftwaresInventario_DispositivoId",
                table: "SoftwaresInventario",
                column: "DispositivoId");

            migrationBuilder.CreateIndex(
                name: "IX_SoftwaresInventario_Nome",
                table: "SoftwaresInventario",
                column: "Nome");

            migrationBuilder.CreateIndex(
                name: "IX_VolumesInventario_DispositivoId",
                table: "VolumesInventario",
                column: "DispositivoId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DiscosInventario");

            migrationBuilder.DropTable(
                name: "RedesInventario");

            migrationBuilder.DropTable(
                name: "SessoesInventario");

            migrationBuilder.DropTable(
                name: "SoftwaresInventario");

            migrationBuilder.DropTable(
                name: "VolumesInventario");

            migrationBuilder.DropTable(
                name: "InventariosDispositivo");
        }
    }
}
