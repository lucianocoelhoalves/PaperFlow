using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace PaperFlow.Models;

public class CategoriaModel
{
    public int IdCategoria { get; set; }

    [Required(ErrorMessage = "Informe o nome da categoria.")]
    [MaxLength(128, ErrorMessage = "O nome deve ter no máximo 128 caracteres.")]
    public string Nome { get; set; }

    [JsonIgnore]
    public ICollection<ProdutoModel> Produtos { get; set; } = new List<ProdutoModel>();

    [NotMapped]
    public bool PodeExcluir { get; set; } = true;
}
