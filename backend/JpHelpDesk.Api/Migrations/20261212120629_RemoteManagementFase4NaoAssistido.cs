using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JpHelpDesk.Api.Migrations
{
    /// <inheritdoc />
    public partial class RemoteManagementFase4NaoAssistido : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AcessoNaoAssistido",
                table: "Usuarios",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "AcessoNaoAssistidoHabilitado",
                table: "Dispositivos",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AcessoNaoAssistido",
                table: "Usuarios");

            migrationBuilder.DropColumn(
                name: "AcessoNaoAssistidoHabilitado",
                table: "Dispositivos");
        }
    }
}
