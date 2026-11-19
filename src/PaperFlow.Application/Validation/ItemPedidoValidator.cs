using PaperFlow.Models;

namespace PaperFlow.Validators;

public sealed class ItemPedidoValidator : ValidatorBase
{
    public ValidationErrors Validate(ItemPedidoModel item)
    {
        var errors = new ValidationErrors();

        MinValue(item.IdPedido, 1, nameof(item.IdPedido), "Pedido não informado.", errors);
        MinValue(item.IdProduto, 1, nameof(item.IdProduto), "Selecione um produto.", errors);
        MinValue(item.Quantidade, 1, nameof(item.Quantidade), "A quantidade deve ser maior que zero.", errors);
        MaiorQue(item.ValorUnitario, 0d, nameof(item.ValorUnitario), "O valor unitário deve ser maior que zero.", errors);

        return errors;
    }
}
