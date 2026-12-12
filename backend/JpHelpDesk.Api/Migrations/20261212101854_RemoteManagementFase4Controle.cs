using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JpHelpDesk.Api.Migrations
{
    /// <inheritdoc />
    public partial class RemoteManagementFase4Controle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Controle",
                table: "SessoesRemotas",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ControleRetiradoEm",
                table: "SessoesRemotas",
                type: "datetimeoffset",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Controle",
                table: "SessoesRemotas");

            migrationBuilder.DropColumn(
                name: "ControleRetiradoEm",
                table: "SessoesRemotas");
        }
    }
}
