using PaperFlow.Services;

namespace PaperFlow.Validators;

public sealed class PedidoValidator : ValidatorBase
{
    public ValidationErrors ValidateCriacao(int clienteId, DateTime? dataPrevisaoEntrega, IReadOnlyList<CriarPedidoItemRequest> itens)
    {
        var errors = new ValidationErrors();

        MinValue(clienteId, 1, "ClienteId", "Selecione o cliente para criar o pedido.", errors);
        ValidarPrevisaoEntrega(dataPrevisaoEntrega, errors);
        ValidarItens(itens, errors);

        return errors;
    }

    public ValidationErrors ValidatePrevisaoEntrega(DateTime? dataPrevisaoEntrega)
    {
        var errors = new ValidationErrors();
        ValidarPrevisaoEntrega(dataPrevisaoEntrega, errors);
        return errors;
    }

    private static void ValidarPrevisaoEntrega(DateTime? dataPrevisaoEntrega, ValidationErrors errors)
    {
        if (!dataPrevisaoEntrega.HasValue || dataPrevisaoEntrega.Value == default)
        {
            errors.AddError("DataPrevisaoEntrega", "Informe uma data de previsão de entrega válida.");
        }
    }

    private static void ValidarItens(IReadOnlyList<CriarPedidoItemRequest> itens, ValidationErrors errors)
    {
        if (itens == null || itens.Count == 0)
        {
            errors.AddError("ItensPedido", "Adicione pelo menos um item ao pedido.");
            return;
        }

        if (itens.Select(item => item.IdProduto).Distinct().Count() != itens.Count)
        {
            errors.AddError("ItensPedido", "Não é possível adicionar o mesmo produto mais de uma vez ao pedido.");
        }

        for (var indice = 0; indice < itens.Count; indice++)
        {
            var item = itens[indice];
            MinValue(item.IdProduto, 1, $"ItensPedido[{indice}].IdProduto", "Selecione um produto.", errors);
            MinValue(item.Quantidade, 1, $"ItensPedido[{indice}].Quantidade", "A quantidade deve ser maior que zero.", errors);
            MaiorQue(item.ValorUnitario, 0d, $"ItensPedido[{indice}].ValorUnitario", "O valor unitário deve ser maior que zero.", errors);
        }
    }

    public ValidationErrors ValidateFechamento(int quantidadeItens)
    {
        var errors = new ValidationErrors();

        if (quantidadeItens == 0)
        {
            errors.AddError("ItensPedido", "Não é possível fechar um pedido sem itens.");
        }

        return errors;
    }

    public ValidationErrors ValidateEntrega(DateTime? dataEntrega)
    {
        var errors = new ValidationErrors();

        if (!dataEntrega.HasValue || dataEntrega.Value == default)
        {
            errors.AddError("DataEntrega", "Informe uma data de entrega válida.");
        }

        return errors;
    }

    public ValidationErrors ValidateReabertura(string motivo)
    {
        var errors = new ValidationErrors();

        Required(motivo, "Motivo", "Informe o motivo da reabertura.", errors);

        return errors;
    }

    public ValidationErrors ValidateExclusao(bool emAberto)
    {
        var errors = new ValidationErrors();

        if (!emAberto)
        {
            errors.AddError("DataPedido", "Somente pedidos em aberto podem ser excluídos.");
        }

        return errors;
    }
}
