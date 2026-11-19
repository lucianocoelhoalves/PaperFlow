using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace PaperFlow.Models;

[Table("ItemPedido")]
public class ItemPedidoModel
{
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int IdPedido { get; set; }

    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int IdProduto { get; set; }

    public int Quantidade { get; set; }

    public double ValorUnitario { get; set; }

    [JsonIgnore]
    [ForeignKey("IdPedido")]
    public PedidoModel Pedido { get; set; }

    [ForeignKey("IdProduto")]
    public ProdutoModel Produto { get; set; }

    [NotMapped]
    public double ValorItem => Quantidade * ValorUnitario;
}
