
using PaperFlow.Services;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class ItemPedidoValidatorTests
{
    private readonly ItemPedidoValidator _validator = new();

    private static SalvarItemPedidoRequest CriarItem()
    {
        return new SalvarItemPedidoRequest
        {
            IdPedido = 1,
            IdProduto = 1,
            Quantidade = 1,
            ValorUnitario = 10.00
        };
    }

    private static CriarPedidoItemRequest CriarItemSemPedido()
    {
        return new CriarPedidoItemRequest
        {
            IdProduto = 1,
            Quantidade = 1,
            ValorUnitario = 10.00
        };
    }

    [Fact]
    public void Validate_ItemValido_NaoDeveRetornarErros()
    {
        var item = CriarItem();

        var erros = _validator.Validate(item);

        Assert.False(erros.HasErrors);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_IdPedidoInvalido_DeveRetornarErro(int idPedido)
    {
        var item = CriarItem();
        item.IdPedido = idPedido;

        var erros = _validator.Validate(item);

        Assert.True(erros.HasErrors);
        Assert.Contains(nameof(SalvarItemPedidoRequest.IdPedido), erros.Keys);
        Assert.Contains(
            "Pedido não informado.",
            erros[nameof(SalvarItemPedidoRequest.IdPedido)]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_IdProdutoInvalido_DeveRetornarErro(int idProduto)
    {
        var item = CriarItem();
        item.IdProduto = idProduto;

        var erros = _validator.Validate(item);

        Assert.True(erros.HasErrors);
        Assert.Contains(nameof(SalvarItemPedidoRequest.IdProduto), erros.Keys);
        Assert.Contains(
            "Selecione um produto.",
            erros[nameof(SalvarItemPedidoRequest.IdProduto)]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_QuantidadeInvalida_DeveRetornarErro(int quantidade)
    {
        var item = CriarItem();
        item.Quantidade = quantidade;

        var erros = _validator.Validate(item);

        Assert.True(erros.HasErrors);
        Assert.Contains(nameof(SalvarItemPedidoRequest.Quantidade), erros.Keys);
        Assert.Contains(
            "A quantidade deve ser maior que zero.",
            erros[nameof(SalvarItemPedidoRequest.Quantidade)]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_ValorUnitarioInvalido_DeveRetornarErro(double valor)
    {
        var item = CriarItem();
        item.ValorUnitario = valor;

        var erros = _validator.Validate(item);

        Assert.True(erros.HasErrors);
        Assert.Contains(nameof(SalvarItemPedidoRequest.ValorUnitario), erros.Keys);
        Assert.Contains(
            "O valor unitário deve ser maior que zero.",
            erros[nameof(SalvarItemPedidoRequest.ValorUnitario)]);
    }

    [Fact]
    public void Validate_ValorUnitarioPositivoProximoDeZero_NaoDeveRetornarErros()
    {
        var item = CriarItem();
        item.ValorUnitario = 0.01;

        var erros = _validator.Validate(item);

        Assert.False(erros.HasErrors);
    }

    [Fact]
    public void ValidateSemPedido_ItemValido_NaoDeveRetornarErros()
    {
        var item = CriarItemSemPedido();

        var erros = _validator.ValidateSemPedido(item, new[] { 2, 3 });

        Assert.False(erros.HasErrors);
    }

    [Fact]
    public void ValidateSemPedido_ProdutoDuplicado_DeveUsarMensagemCanonica()
    {
        var item = CriarItemSemPedido();

        var erros = _validator.ValidateSemPedido(item, new[] { 1, 2 });

        Assert.Equal(
            new[] { "Não é possível adicionar o mesmo produto mais de uma vez ao pedido." },
            erros[nameof(CriarPedidoItemRequest.IdProduto)]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ValidateSemPedido_IdProdutoInvalido_DeveUsarMensagemCanonica(int idProduto)
    {
        var item = CriarItemSemPedido();
        item.IdProduto = idProduto;

        var erros = _validator.ValidateSemPedido(item, Array.Empty<int>());

        Assert.Equal(
            new[] { "Selecione um produto." },
            erros[nameof(CriarPedidoItemRequest.IdProduto)]);
    }
}
