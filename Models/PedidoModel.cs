using System.ComponentModel.DataAnnotations.Schema;

namespace PaperFlow.Models;

[Table("Pedido")]
public class PedidoModel
{
    public int IdPedido { get; set; }

    public DateTime? DataCriacao { get; set; }

    public DateTime? DataPedido { get; set; }

    public DateTime? DataPrevisaoEntrega { get; set; }

    public DateTime? DataEntrega { get; set; }

    public DateTime? DataReabertura { get; set; }

    public string MotivoReabertura { get; set; }

    public double? ValorTotal { get; set; }

    public int IdCliente { get; set; }

    [ForeignKey("IdCliente")]
    public ClienteModel Cliente { get; set; }

    public EnderecoModel EnderecoEntrega { get; set; }

    public ICollection<ItemPedidoModel> ItensPedido { get; set; } = new List<ItemPedidoModel>();

    [NotMapped]
    public int Qtde => ItensPedido?.Sum(item => item.Quantidade) ?? 0;

    [NotMapped]
    public string Situacao => !DataPedido.HasValue
        ? "Em aberto"
        : DataEntrega.HasValue ? "Entregue" : "Finalizado";

    [NotMapped]
    public bool PodeFechar => !DataPedido.HasValue && ItensPedido.Any();

    [NotMapped]
    public bool PodeEntregar => DataPedido.HasValue && !DataEntrega.HasValue;

    [NotMapped]
    public bool PodeReabrir => DataEntrega.HasValue;

    [NotMapped]
    public bool PodeExcluir => !DataPedido.HasValue;
}
