
using PaperFlow.Models;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class PedidoValidatorTests
{
    private readonly PedidoValidator _validator = new();

    private static ItemPedidoModel CriarItem(int idProduto = 1)
    {
        return new ItemPedidoModel
        {
            IdPedido = 1,
            IdProduto = idProduto,
            Quantidade = 2,
            ValorUnitario = 10.00
        };
    }

    [Fact]
    public void ValidateCriacao_DadosValidos_NaoDeveRetornarErros()
    {
        var itens = new List<ItemPedidoModel> { CriarItem() };

        var erros = _validator.ValidateCriacao(
            1, new DateTime(2026, 12, 10), itens);

        Assert.False(erros.HasErrors);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ValidateCriacao_ClienteInvalido_DeveRetornarErro(int clienteId)
    {
        var itens = new List<ItemPedidoModel> { CriarItem() };

        var erros = _validator.ValidateCriacao(
            clienteId, new DateTime(2026, 12, 10), itens);

        Assert.Contains("ClienteId", erros.Keys);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("default")]
    public void ValidateCriacao_PrevisaoInvalida_DeveRetornarErro(string? data)
    {
        var itens = new List<ItemPedidoModel> { CriarItem() };
        DateTime? previsao = data == "default" ? default(DateTime) : null;

        var erros = _validator.ValidateCriacao(1, previsao, itens);

        Assert.Contains("DataPrevisaoEntrega", erros.Keys);
    }

    [Fact]
    public void ValidateCriacao_SemItens_DeveRetornarErro()
    {
        var erros = _validator.ValidateCriacao(
            1, new DateTime(2026, 12, 10), new List<ItemPedidoModel>());

        Assert.Contains("ItensPedido", erros.Keys);
        Assert.Contains(
            "Adicione pelo menos um item ao pedido.",
            erros["ItensPedido"]);
    }

    [Fact]
    public void ValidateCriacao_ItensNulos_DeveRetornarErro()
    {
        var erros = _validator.ValidateCriacao(
            1, new DateTime(2026, 12, 10), null!);

        Assert.Contains("ItensPedido", erros.Keys);
    }

    [Fact]
    public void ValidateCriacao_ProdutosDuplicados_DeveRetornarErro()
    {
        var itens = new List<ItemPedidoModel>
        {
            CriarItem(1),
            CriarItem(1)
        };

        var erros = _validator.ValidateCriacao(
            1, new DateTime(2026, 12, 10), itens);

        Assert.Contains("ItensPedido", erros.Keys);
        Assert.Contains(
            "Não é possível adicionar o mesmo produto mais de uma vez ao pedido.",
            erros["ItensPedido"]);
    }

    [Fact]
    public void ValidateCriacao_ProdutoInvalido_DeveIdentificarIndiceDoItem()
    {
        var itens = new List<ItemPedidoModel> { CriarItem(0) };

        var erros = _validator.ValidateCriacao(
            1, new DateTime(2026, 12, 10), itens);

        Assert.Contains("ItensPedido[0].IdProduto", erros.Keys);
    }

    [Fact]
    public void ValidateCriacao_QuantidadeInvalida_DeveIdentificarIndiceDoItem()
    {
        var item = CriarItem();
        item.Quantidade = 0;

        var erros = _validator.ValidateCriacao(
            1, new DateTime(2026, 12, 10),
            new List<ItemPedidoModel> { item });

        Assert.Contains("ItensPedido[0].Quantidade", erros.Keys);
    }

    [Fact]
    public void ValidateCriacao_ValorUnitarioInvalido_DeveIdentificarIndiceDoItem()
    {
        var item = CriarItem();
        item.ValorUnitario = 0;

        var erros = _validator.ValidateCriacao(
            1, new DateTime(2026, 12, 10),
            new List<ItemPedidoModel> { item });

        Assert.Contains("ItensPedido[0].ValorUnitario", erros.Keys);
    }

    [Fact]
    public void ValidatePrevisaoEntrega_DataValida_NaoDeveRetornarErros()
    {
        var erros = _validator.ValidatePrevisaoEntrega(
            new DateTime(2026, 12, 10));

        Assert.False(erros.HasErrors);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("default")]
    public void ValidatePrevisaoEntrega_DataInvalida_DeveRetornarErro(string? data)
    {
        DateTime? previsao = data == "default" ? default(DateTime) : null;

        var erros = _validator.ValidatePrevisaoEntrega(previsao);

        Assert.Contains("DataPrevisaoEntrega", erros.Keys);
    }

    [Fact]
    public void ValidateFechamento_ComItens_NaoDeveRetornarErros()
    {
        var erros = _validator.ValidateFechamento(1);

        Assert.False(erros.HasErrors);
    }

    [Fact]
    public void ValidateFechamento_SemItens_DeveRetornarErro()
    {
        var erros = _validator.ValidateFechamento(0);

        Assert.Contains("ItensPedido", erros.Keys);
        Assert.Contains(
            "Não é possível fechar um pedido sem itens.",
            erros["ItensPedido"]);
    }

    [Fact]
    public void ValidateEntrega_DataValida_NaoDeveRetornarErros()
    {
        var erros = _validator.ValidateEntrega(
            new DateTime(2026, 12, 10));

        Assert.False(erros.HasErrors);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("default")]
    public void ValidateEntrega_DataInvalida_DeveRetornarErro(string? data)
    {
        DateTime? entrega = data == "default" ? default(DateTime) : null;

        var erros = _validator.ValidateEntrega(entrega);

        Assert.Contains("DataEntrega", erros.Keys);
    }

    [Fact]
    public void ValidateReabertura_MotivoValido_NaoDeveRetornarErros()
    {
        var erros = _validator.ValidateReabertura("Correção de dados");

        Assert.False(erros.HasErrors);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void ValidateReabertura_MotivoAusente_DeveRetornarErro(string? motivo)
    {
        var erros = _validator.ValidateReabertura(motivo!);

        Assert.Contains("Motivo", erros.Keys);
        Assert.Contains(
            "Informe o motivo da reabertura.",
            erros["Motivo"]);
    }

    [Fact]
    public void ValidateExclusao_PedidoEmAberto_NaoDeveRetornarErros()
    {
        var erros = _validator.ValidateExclusao(true);

        Assert.False(erros.HasErrors);
    }

    [Fact]
    public void ValidateExclusao_PedidoFinalizado_DeveRetornarErro()
    {
        var erros = _validator.ValidateExclusao(false);

        Assert.Contains("DataPedido", erros.Keys);
        Assert.Contains(
            "Somente pedidos em aberto podem ser excluídos.",
            erros["DataPedido"]);
    }
}
