
using PaperFlow.Models;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class CategoriaValidatorTests
{
    private readonly CategoriaValidator _validator = new();

    private static CategoriaModel CriarCategoria(string? nome = "Categoria Teste")
    {
        return new CategoriaModel
        {
            Nome = nome!
        };
    }

    [Fact]
    public void Validate_CategoriaValida_NaoDeveRetornarErros()
    {
        var categoria = CriarCategoria();

        var erros = _validator.Validate(categoria);

        Assert.False(erros.HasErrors);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    public void Validate_NomeAusente_DeveRetornarErro(string? nome)
    {
        var categoria = CriarCategoria(nome);

        var erros = _validator.Validate(categoria);

        Assert.True(erros.HasErrors);
        Assert.Contains(nameof(CategoriaModel.Nome), erros.Keys);
        Assert.Contains(
            "Informe o nome da categoria.",
            erros[nameof(CategoriaModel.Nome)]);
    }

    [Fact]
    public void Validate_NomeCom128Caracteres_NaoDeveRetornarErros()
    {
        var categoria = CriarCategoria(new string('A', 128));

        var erros = _validator.Validate(categoria);

        Assert.False(erros.HasErrors);
    }

    [Fact]
    public void Validate_NomeCom129Caracteres_DeveRetornarErro()
    {
        var categoria = CriarCategoria(new string('A', 129));

        var erros = _validator.Validate(categoria);

        Assert.True(erros.HasErrors);
        Assert.Contains(nameof(CategoriaModel.Nome), erros.Keys);
        Assert.Contains(
            "O nome deve ter no máximo 128 caracteres.",
            erros[nameof(CategoriaModel.Nome)]);
    }
}
