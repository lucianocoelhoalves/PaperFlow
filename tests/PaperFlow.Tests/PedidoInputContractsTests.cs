using System.Text.Json;
using PaperFlow.Controllers.Api;
using PaperFlow.Models;
using PaperFlow.Services;

namespace PaperFlow.Tests;

public class PedidoInputContractsTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public void CriarPedidoRequest_DeveDesserializarPayloadSemIdPedido()
    {
        const string json = """
            {
              "clienteId": 7,
              "dataPrevisaoEntrega": "2026-12-10T00:00:00",
              "itens": [
                { "idProduto": 3, "quantidade": 2, "valorUnitario": 12.5 }
              ]
            }
            """;

        var request = JsonSerializer.Deserialize<CriarPedidoRequest>(json, JsonOptions)!;

        Assert.Equal(7, request.ClienteId);
        Assert.Equal(new DateTime(2026, 12, 10), request.DataPrevisaoEntrega);
        var item = Assert.Single(request.Itens);
        Assert.Equal(3, item.IdProduto);
        Assert.Equal(2, item.Quantidade);
        Assert.Equal(12.5, item.ValorUnitario);
        Assert.DoesNotContain(
            typeof(CriarPedidoItemRequest).GetProperties(),
            propriedade => propriedade.Name == "IdPedido");
    }

    [Fact]
    public void CriarPedidoRequest_DeveSerializarSomenteCamposDoContrato()
    {
        var request = new CriarPedidoRequest
        {
            ClienteId = 7,
            DataPrevisaoEntrega = new DateTime(2026, 12, 10),
            Itens = new List<CriarPedidoItemRequest>
            {
                new() { IdProduto = 3, Quantidade = 2, ValorUnitario = 12.5 }
            }
        };

        using var documento = JsonDocument.Parse(JsonSerializer.Serialize(request, JsonOptions));
        var raiz = documento.RootElement;

        Assert.Equal(
            new[] { "clienteId", "dataPrevisaoEntrega", "itens" },
            NomesPropriedades(raiz));
        var item = Assert.Single(raiz.GetProperty("itens").EnumerateArray());
        Assert.Equal(
            new[] { "idProduto", "quantidade", "valorUnitario" },
            NomesPropriedades(item));
    }

    [Fact]
    public void SalvarItemPedidoRequest_DeveDesserializarIdPedidoDoCorpo()
    {
        const string json = """
            {
              "idPedido": 9,
              "idProduto": 4,
              "quantidade": 5,
              "valorUnitario": 7.25
            }
            """;

        var request = JsonSerializer.Deserialize<SalvarItemPedidoRequest>(json, JsonOptions)!;

        Assert.Equal(9, request.IdPedido);
        Assert.Equal(4, request.IdProduto);
        Assert.Equal(5, request.Quantidade);
        Assert.Equal(7.25, request.ValorUnitario);
    }

    [Fact]
    public void Controllers_DevemReceberContratosDeEntradaDaApplication()
    {
        var criar = typeof(PedidosController).GetMethod(nameof(PedidosController.Criar))!;
        var salvar = typeof(ItensPedidoController).GetMethod(nameof(ItensPedidoController.Salvar))!;

        Assert.Equal(typeof(CriarPedidoRequest), Assert.Single(criar.GetParameters()).ParameterType);
        Assert.Equal(typeof(SalvarItemPedidoRequest), Assert.Single(salvar.GetParameters()).ParameterType);
        Assert.DoesNotContain(typeof(ItemPedidoModel), criar.GetParameters().Select(parametro => parametro.ParameterType));
        Assert.DoesNotContain(typeof(ItemPedidoModel), salvar.GetParameters().Select(parametro => parametro.ParameterType));
    }

    private static string[] NomesPropriedades(JsonElement elemento) =>
        elemento.EnumerateObject().Select(propriedade => propriedade.Name).OrderBy(nome => nome).ToArray();
}
