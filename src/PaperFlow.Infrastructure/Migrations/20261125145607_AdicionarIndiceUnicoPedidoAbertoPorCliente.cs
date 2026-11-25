using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaperFlow.Migrations
{
    /// <inheritdoc />
    public partial class AdicionarIndiceUnicoPedidoAbertoPorCliente : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Pedido_IdCliente_DataPedido_EmAberto",
                table: "Pedido",
                column: "IdCliente",
                unique: true,
                filter: "\"DataPedido\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Pedido_IdCliente_DataPedido_EmAberto",
                table: "Pedido");
        }
    }
}
