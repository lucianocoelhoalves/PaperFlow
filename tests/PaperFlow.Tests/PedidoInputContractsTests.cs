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

    [Fact]
    public async Task Criar_ComCorpoNulo_DeveEncaminharValoresPadraoParaValidacao()
    {
        var servico = new PedidoServiceFalso();
        var controller = new PedidosController(servico);

        await controller.Criar(null!);

        Assert.Equal(0, servico.ClienteId);
        Assert.Null(servico.Previsao);
        Assert.Null(servico.Itens);
    }

    [Fact]
    public async Task AtualizarPrevisaoEntrega_ComCorpoNulo_DeveEncaminharNull()
    {
        var servico = new PedidoServiceFalso();
        var controller = new PedidosController(servico);

        await controller.AtualizarPrevisaoEntrega(1, null!);

        Assert.Null(servico.Previsao);
    }

    [Fact]
    public async Task SalvarItem_ComCorpoNulo_DeveEncaminharRequestVazio()
    {
        var servico = new ItemPedidoServiceFalso();
        var controller = new ItensPedidoController(servico);

        await controller.Salvar(null!);

        var item = Assert.IsType<SalvarItemPedidoRequest>(servico.Item);
        Assert.Equal(0, item.IdPedido);
        Assert.Equal(0, item.IdProduto);
        Assert.Equal(0, item.Quantidade);
        Assert.Equal(0d, item.ValorUnitario);
    }

    private sealed class PedidoServiceFalso : IPedidoService
    {
        public int ClienteId { get; private set; }
        public DateTime? Previsao { get; private set; }
        public IReadOnlyList<CriarPedidoItemRequest> Itens { get; private set; } = null!;

        public Task<ServiceResult<PedidoModel>> CriarOuObterAbertoAsync(
            int clienteId,
            DateTime? dataPrevisaoEntrega,
            IReadOnlyList<CriarPedidoItemRequest> itens)
        {
            ClienteId = clienteId;
            Previsao = dataPrevisaoEntrega;
            Itens = itens;
            return Task.FromResult(ServiceResult<PedidoModel>.Ok(new PedidoModel()));
        }

        public Task<ServiceResult> AtualizarPrevisaoEntregaAsync(int id, DateTime? dataPrevisaoEntrega)
        {
            Previsao = dataPrevisaoEntrega;
            return Task.FromResult(ServiceResult.Ok());
        }

        public Task<IReadOnlyList<PedidoModel>> ListarAsync() => throw new NotImplementedException();
        public Task<IReadOnlyList<PedidoModel>> ListarPorClienteAsync(int clienteId) => throw new NotImplementedException();
        public Task<PedidoModel> ObterAsync(int id) => throw new NotImplementedException();
        public Task<ServiceResult<PedidoModel>> CriarOuObterAbertoAsync(int clienteId, DateTime? dataPrevisaoEntrega) => throw new NotImplementedException();
        public Task<ServiceResult> ExcluirAsync(int id) => throw new NotImplementedException();
        public Task<ServiceResult> FecharAsync(int id) => throw new NotImplementedException();
        public Task<ServiceResult> EntregarAsync(int idPedido, DateTime? dataEntrega) => throw new NotImplementedException();
        public Task<ServiceResult> ReabrirAsync(int idPedido, string motivo) => throw new NotImplementedException();
    }

    private sealed class ItemPedidoServiceFalso : IItemPedidoService
    {
        public SalvarItemPedidoRequest Item { get; private set; } = null!;

        public Task<ServiceResult> SalvarAsync(SalvarItemPedidoRequest item)
        {
            Item = item;
            return Task.FromResult(ServiceResult.Ok());
        }

        public Task<IReadOnlyList<ItemPedidoModel>> ListarAsync(int pedidoId) => throw new NotImplementedException();
        public Task<ItemPedidoModel> ObterAsync(int pedidoId, int produtoId) => throw new NotImplementedException();
        public Task<IReadOnlyList<ProdutoModel>> ListarProdutosAsync() => throw new NotImplementedException();
        public Task<ServiceResult> ExcluirAsync(int pedidoId, int produtoId) => throw new NotImplementedException();
    }

    private static string[] NomesPropriedades(JsonElement elemento) =>
        elemento.EnumerateObject().Select(propriedade => propriedade.Name).OrderBy(nome => nome).ToArray();
}
