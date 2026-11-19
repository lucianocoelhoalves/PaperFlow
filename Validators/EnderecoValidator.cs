using PaperFlow.Models;

namespace PaperFlow.Validators;

public sealed class EnderecoValidator : ValidatorBase
{
    public ValidationErrors Validate(EnderecoModel endereco)
    {
        var errors = new ValidationErrors();

        Required(endereco.Logradouro, nameof(endereco.Logradouro), "Informe o logradouro.", errors);
        Required(endereco.Numero, nameof(endereco.Numero), "Informe o número.", errors);
        Required(endereco.Bairro, nameof(endereco.Bairro), "Informe o bairro.", errors);
        Required(endereco.Cidade, nameof(endereco.Cidade), "Informe a cidade.", errors);

        Required(endereco.Estado, nameof(endereco.Estado), "Informe o estado.", errors);
        Matches(endereco.Estado, @"^[A-Za-z]{2}$", nameof(endereco.Estado), "Informe a sigla do estado com 2 letras.", errors);

        Required(endereco.CEP, nameof(endereco.CEP), "Informe o CEP.", errors);
        Matches(endereco.CEP, @"^\d{5}-?\d{3}$", nameof(endereco.CEP), "Informe um CEP válido com 8 dígitos.", errors);

        return errors;
    }
}
