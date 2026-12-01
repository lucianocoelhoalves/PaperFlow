using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using PaperFlow.Services;

namespace PaperFlow.Models;

[Table("Cliente")]
public class ClienteModel : UsuarioModel
{
    [Column(TypeName = "char(14)")]
    public string CPF { get; set; }

    public DateTime DataNascimento { get; set; }

    [NotMapped]
    public int Idade => CalcularIdade(PaperFlowTime.Now, DataNascimento);

    public static int CalcularIdade(DateTime hoje, DateTime dataNascimento) =>
        (int)Math.Floor((hoje - dataNascimento).TotalDays / 365.2425);

    public ICollection<EnderecoModel> Enderecos { get; set; } = new List<EnderecoModel>();

    [JsonIgnore]
    public ICollection<PedidoModel> Pedidos { get; set; } = new List<PedidoModel>();

    [NotMapped]
    public bool PodeExcluir { get; set; } = true;
}
