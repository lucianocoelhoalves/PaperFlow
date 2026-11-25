namespace PaperFlow.Services;

public sealed class CriarPedidoRequest
{
    public int ClienteId { get; set; }
    public DateTime? DataPrevisaoEntrega { get; set; }
    public IReadOnlyList<CriarPedidoItemRequest> Itens { get; set; } = new List<CriarPedidoItemRequest>();
}

public sealed class CriarPedidoItemRequest
{
    public int IdProduto { get; set; }
    public int Quantidade { get; set; }
    public double ValorUnitario { get; set; }
}

public sealed class SalvarItemPedidoRequest
{
    public int IdPedido { get; set; }
    public int IdProduto { get; set; }
    public int Quantidade { get; set; }
    public double ValorUnitario { get; set; }
}
