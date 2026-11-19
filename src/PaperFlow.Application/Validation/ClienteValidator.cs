using PaperFlow.Models;

namespace PaperFlow.Validators;

public sealed class ClienteValidator : ValidatorBase
{
    public ValidationErrors Validate(ClienteModel cliente, bool inclusao)
    {
        var errors = new ValidationErrors();

        Required(cliente.Nome, nameof(cliente.Nome), "Informe o nome do cliente.", errors);
        MaxLength(cliente.Nome, 255, nameof(cliente.Nome), "O nome deve ter no máximo 255 caracteres.", errors);

        return errors;
    }
}
