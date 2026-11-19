using PaperFlow.Models;

namespace PaperFlow.Validators;

public sealed class ProdutoValidator : ValidatorBase
{
    public ValidationErrors Validate(ProdutoModel produto)
    {
        var errors = new ValidationErrors();

        Required(produto.Nome, nameof(produto.Nome), "Informe o nome do produto.", errors);
        MaxLength(produto.Nome, 128, nameof(produto.Nome), "O nome deve ter no máximo 128 caracteres.", errors);
        MinValue(produto.IdCategoria, 1, nameof(produto.IdCategoria), "Selecione uma categoria.", errors);

        return errors;
    }
}
