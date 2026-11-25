
using PaperFlow.Services;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class PedidoValidatorTests
{
    private readonly PedidoValidator _validator = new();

    private static CriarPedidoItemRequest CriarItem(int idProduto = 1)
    {
        return new CriarPedidoItemRequest
        {
            IdProduto = idProduto,
            Quantidade = 2,
            ValorUnitario = 10.00
        };
    }

    [Fact]
    public void ValidateCriacao_DadosValidos_NaoDeveRetornarErros()
    {
        var itens = new List<CriarPedidoItemRequest> { CriarItem() };

        var erros = _validator.ValidateCriacao(
            1, new DateTime(2026, 12, 10), itens);

        Assert.False(erros.HasErrors);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ValidateCriacao_ClienteInvalido_DeveRetornarErro(int clienteId)
    {
        var itens = new List<CriarPedidoItemRequest> { CriarItem() };

        var erros = _validator.ValidateCriacao(
            clienteId, new DateTime(2026, 12, 10), itens);

        Assert.Contains("ClienteId", erros.Keys);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("default")]
    public void ValidateCriacao_PrevisaoInvalida_DeveRetornarErro(string? data)
    {
        var itens = new List<CriarPedidoItemRequest> { CriarItem() };
        DateTime? previsao = data == "default" ? default(DateTime) : null;

        var erros = _validator.ValidateCriacao(1, previsao, itens);

        Assert.Contains("DataPrevisaoEntrega", erros.Keys);
    }

    [Fact]
    public void ValidateCriacao_SemItens_DeveRetornarErro()
    {
        var erros = _validator.ValidateCriacao(
            1, new DateTime(2026, 12, 10), new List<CriarPedidoItemRequest>());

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
        var itens = new List<CriarPedidoItemRequest>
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
        var itens = new List<CriarPedidoItemRequest> { CriarItem(0) };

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
            new List<CriarPedidoItemRequest> { item });

        Assert.Contains("ItensPedido[0].Quantidade", erros.Keys);
    }

    [Fact]
    public void ValidateCriacao_ValorUnitarioInvalido_DeveIdentificarIndiceDoItem()
    {
        var item = CriarItem();
        item.ValorUnitario = 0;

        var erros = _validator.ValidateCriacao(
            1, new DateTime(2026, 12, 10),
            new List<CriarPedidoItemRequest> { item });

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

    [Fact]
    public void ValidateCriacao_ClienteInvalido_DeveUsarMensagemCanonica()
    {
        var erros = _validator.ValidateCriacao(
            0, new DateTime(2026, 12, 10), new List<CriarPedidoItemRequest> { CriarItem() });

        Assert.Equal(new[] { "Selecione o cliente para criar o pedido." }, erros["ClienteId"]);
    }

    [Fact]
    public void ValidateCriacao_PrevisaoInvalida_DeveUsarMensagemCanonica()
    {
        var erros = _validator.ValidateCriacao(
            1, null, new List<CriarPedidoItemRequest> { CriarItem() });

        Assert.Equal(
            new[] { "Informe uma data de previsão de entrega válida." },
            erros["DataPrevisaoEntrega"]);
    }

    [Fact]
    public void ValidateCriacao_ItensComValoresNegativos_DeveUsarMensagensCanonicasNoIndiceUm()
    {
        var segundoItem = CriarItem(2);
        segundoItem.IdProduto = -1;
        segundoItem.Quantidade = -1;
        segundoItem.ValorUnitario = -10.00;

        var erros = _validator.ValidateCriacao(
            1,
            new DateTime(2026, 12, 10),
            new List<CriarPedidoItemRequest> { CriarItem(1), segundoItem });

        Assert.Equal(new[] { "Selecione um produto." }, erros["ItensPedido[1].IdProduto"]);
        Assert.Equal(new[] { "A quantidade deve ser maior que zero." }, erros["ItensPedido[1].Quantidade"]);
        Assert.Equal(new[] { "O valor unitário deve ser maior que zero." }, erros["ItensPedido[1].ValorUnitario"]);
    }

    [Fact]
    public void ValidateCriacao_DataPassadaOuExtrema_DeveSerAceita()
    {
        var itensPassado = new List<CriarPedidoItemRequest> { CriarItem() };
        var itensExtremos = new List<CriarPedidoItemRequest> { CriarItem() };

        var errosPassado = _validator.ValidateCriacao(1, new DateTime(2000, 1, 1), itensPassado);
        var errosExtremos = _validator.ValidateCriacao(1, DateTime.MaxValue, itensExtremos);

        Assert.False(errosPassado.HasErrors);
        Assert.False(errosExtremos.HasErrors);
    }

    [Fact]
    public void ValidateCriacao_ItemNulo_DeveLancarNullReferenceException()
    {
        var itens = new List<CriarPedidoItemRequest> { null! };

        Assert.Throws<NullReferenceException>(() =>
            _validator.ValidateCriacao(1, new DateTime(2026, 12, 10), itens));
    }

    [Fact]
    public void ValidateFechamento_QuantidadeNegativa_DeveSerAceita()
    {
        var erros = _validator.ValidateFechamento(-1);

        Assert.False(erros.HasErrors);
    }

    [Fact]
    public void ValidateEntrega_DataInvalida_DeveUsarMensagemCanonica()
    {
        var erros = _validator.ValidateEntrega(null);

        Assert.Equal(new[] { "Informe uma data de entrega válida." }, erros["DataEntrega"]);
    }

    [Fact]
    public void ValidateReabertura_MotivoLongo_DeveSerAceito()
    {
        var erros = _validator.ValidateReabertura(new string('A', 1000));

        Assert.False(erros.HasErrors);
    }
}
