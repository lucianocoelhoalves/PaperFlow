using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaperFlow.Migrations
{
    /// <inheritdoc />
    public partial class AdicionarReaberturaPedido : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DataReabertura",
                table: "Pedido",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MotivoReabertura",
                table: "Pedido",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DataReabertura",
                table: "Pedido");

            migrationBuilder.DropColumn(
                name: "MotivoReabertura",
                table: "Pedido");
        }
    }
}
