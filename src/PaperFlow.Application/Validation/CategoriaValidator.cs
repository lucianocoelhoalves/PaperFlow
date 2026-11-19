using PaperFlow.Models;

namespace PaperFlow.Validators;

public sealed class CategoriaValidator : ValidatorBase
{
    public ValidationErrors Validate(CategoriaModel categoria)
    {
        var errors = new ValidationErrors();

        Required(categoria.Nome, nameof(categoria.Nome), "Informe o nome da categoria.", errors);
        MaxLength(categoria.Nome, 128, nameof(categoria.Nome), "O nome deve ter no máximo 128 caracteres.", errors);

        return errors;
    }
}
