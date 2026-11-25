
using PaperFlow.Models;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class ProdutoValidatorTests
{
    private readonly ProdutoValidator _validator = new();

    private static ProdutoModel CriarProduto(string? nome = "Produto Teste")
    {
        return new ProdutoModel
        {
            Nome = nome!,
            Estoque = 10,
            Preco = 50.00,
            IdCategoria = 1
        };
    }

    [Fact]
    public void Validate_ProdutoValido_NaoDeveRetornarErros()
    {
        var produto = CriarProduto();

        var erros = _validator.Validate(produto);

        Assert.False(erros.HasErrors);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    public void Validate_NomeAusente_DeveRetornarErro(string? nome)
    {
        var produto = CriarProduto(nome);

        var erros = _validator.Validate(produto);

        Assert.True(erros.HasErrors);
        Assert.Contains(nameof(ProdutoModel.Nome), erros.Keys);
        Assert.Contains(
            "Informe o nome do produto.",
            erros[nameof(ProdutoModel.Nome)]);
    }

    [Fact]
    public void Validate_NomeCom128Caracteres_NaoDeveRetornarErros()
    {
        var produto = CriarProduto(new string('A', 128));

        var erros = _validator.Validate(produto);

        Assert.False(erros.HasErrors);
    }

    [Fact]
    public void Validate_NomeCom129Caracteres_DeveRetornarErro()
    {
        var produto = CriarProduto(new string('A', 129));

        var erros = _validator.Validate(produto);

        Assert.True(erros.HasErrors);
        Assert.Contains(nameof(ProdutoModel.Nome), erros.Keys);
        Assert.Contains(
            "O nome deve ter no máximo 128 caracteres.",
            erros[nameof(ProdutoModel.Nome)]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_CategoriaInvalida_DeveRetornarErro(int idCategoria)
    {
        var produto = CriarProduto();
        produto.IdCategoria = idCategoria;

        var erros = _validator.Validate(produto);

        Assert.True(erros.HasErrors);
        Assert.Contains(nameof(ProdutoModel.IdCategoria), erros.Keys);
        Assert.Contains(
            "Selecione uma categoria.",
            erros[nameof(ProdutoModel.IdCategoria)]);
    }

    [Fact]
    public void Validate_CategoriaComIdUm_NaoDeveRetornarErros()
    {
        var produto = CriarProduto();
        produto.IdCategoria = 1;

        var erros = _validator.Validate(produto);

        Assert.False(erros.HasErrors);
    }

    [Theory]
    [InlineData(128, false)]
    [InlineData(129, true)]
    public void Validate_NomeComEspacosNasExtremidades_DeveAplicarLimiteAposTrim(
        int tamanho,
        bool deveFalhar)
    {
        var produto = CriarProduto($" {new string('A', tamanho)} ");

        var erros = _validator.Validate(produto);

        Assert.Equal(deveFalhar, erros.HasErrors);
        if (deveFalhar)
        {
            Assert.Equal(
                new[] { "O nome deve ter no máximo 128 caracteres." },
                erros[nameof(ProdutoModel.Nome)]);
        }
    }

    [Fact]
    public void Validate_NomeEIdCategoriaInvalidos_DeveAcumularErrosSemCurtoCircuito()
    {
        var produto = CriarProduto(" ");
        produto.IdCategoria = 0;

        var erros = _validator.Validate(produto);

        Assert.Equal(2, erros.Count);
        Assert.Equal(new[] { "Informe o nome do produto." }, erros[nameof(ProdutoModel.Nome)]);
        Assert.Equal(new[] { "Selecione uma categoria." }, erros[nameof(ProdutoModel.IdCategoria)]);
    }

    [Fact]
    public void Validate_EstoqueEPrecoNegativos_NaoDevemRetornarErros()
    {
        var produto = CriarProduto();
        produto.Estoque = -1;
        produto.Preco = -10.00;

        var erros = _validator.Validate(produto);

        Assert.False(erros.HasErrors);
    }

    [Fact]
    public void Validate_IdCategoriaAcimaDeUm_NaoDeveRetornarErros()
    {
        var produto = CriarProduto();
        produto.IdCategoria = 999;

        var erros = _validator.Validate(produto);

        Assert.False(erros.HasErrors);
    }
}
