using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace PaperFlow.Models;

public class ProdutoModel
{
    public int IdProduto { get; set; }

    [Required(ErrorMessage = "Informe o nome do produto.")]
    [MaxLength(128, ErrorMessage = "O nome deve ter no máximo 128 caracteres.")]
    public string Nome { get; set; }

    public int Estoque { get; set; }

    public double Preco { get; set; }

    public int IdCategoria { get; set; }

    [ForeignKey("IdCategoria")]
    public CategoriaModel Categoria { get; set; }

    [JsonIgnore]
    public ICollection<ItemPedidoModel> ItensPedido { get; set; } = new List<ItemPedidoModel>();

    [NotMapped]
    public bool PodeExcluir { get; set; } = true;
}
