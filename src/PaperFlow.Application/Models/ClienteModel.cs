using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace PaperFlow.Models;

[Table("Cliente")]
public class ClienteModel : UsuarioModel
{
    [Column(TypeName = "char(14)")]
    public string CPF { get; set; }

    public DateTime DataNascimento { get; set; }

    [NotMapped]
    public int Idade => (int)Math.Floor((DateTime.Now - DataNascimento).TotalDays / 365.2425);

    public ICollection<EnderecoModel> Enderecos { get; set; } = new List<EnderecoModel>();

    [JsonIgnore]
    public ICollection<PedidoModel> Pedidos { get; set; } = new List<PedidoModel>();

    [NotMapped]
    public bool PodeExcluir { get; set; } = true;
}
