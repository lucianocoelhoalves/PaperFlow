using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaperFlow.Migrations
{
    /// <inheritdoc />
    public partial class JobAgendadoNomeCaseInsensitiveUnico : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_JobAgendado_Nome",
                table: "JobAgendado");

            migrationBuilder.Sql("CREATE UNIQUE INDEX \"IX_JobAgendado_Nome\" ON \"JobAgendado\" (lower(\"Nome\"));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_JobAgendado_Nome",
                table: "JobAgendado");

            migrationBuilder.CreateIndex(
                name: "IX_JobAgendado_Nome",
                table: "JobAgendado",
                column: "Nome",
                unique: true);
        }
    }
}
