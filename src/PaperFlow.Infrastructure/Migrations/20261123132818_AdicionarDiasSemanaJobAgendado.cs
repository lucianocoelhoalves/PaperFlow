using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaperFlow.Migrations
{
    /// <inheritdoc />
    public partial class AdicionarDiasSemanaJobAgendado : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DiasSemana",
                table: "JobAgendado",
                type: "character varying(7)",
                maxLength: 7,
                nullable: false,
                defaultValue: "12345");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DiasSemana",
                table: "JobAgendado");
        }
    }
}
