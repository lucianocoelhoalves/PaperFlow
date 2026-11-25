using PaperFlow.Services;

namespace PaperFlow.Validators;

public sealed class ItemPedidoValidator : ValidatorBase
{
    public ValidationErrors Validate(SalvarItemPedidoRequest item)
    {
        var errors = new ValidationErrors();

        MinValue(item.IdPedido, 1, nameof(item.IdPedido), "Pedido não informado.", errors);
        ValidarCampos(item.IdProduto, item.Quantidade, item.ValorUnitario, errors);

        return errors;
    }

    public ValidationErrors ValidateSemPedido(CriarPedidoItemRequest item, IEnumerable<int> produtosJaAdicionados)
    {
        var errors = new ValidationErrors();

        ValidarCampos(item.IdProduto, item.Quantidade, item.ValorUnitario, errors);

        if (produtosJaAdicionados?.Contains(item.IdProduto) == true)
        {
            errors.AddError(
                nameof(item.IdProduto),
                "Não é possível adicionar o mesmo produto mais de uma vez ao pedido.");
        }

        return errors;
    }

    private static void ValidarCampos(int idProduto, int quantidade, double valorUnitario, ValidationErrors errors)
    {
        MinValue(idProduto, 1, nameof(CriarPedidoItemRequest.IdProduto), "Selecione um produto.", errors);
        MinValue(quantidade, 1, nameof(CriarPedidoItemRequest.Quantidade), "A quantidade deve ser maior que zero.", errors);
        MaiorQue(valorUnitario, 0d, nameof(CriarPedidoItemRequest.ValorUnitario), "O valor unitário deve ser maior que zero.", errors);
    }
}
