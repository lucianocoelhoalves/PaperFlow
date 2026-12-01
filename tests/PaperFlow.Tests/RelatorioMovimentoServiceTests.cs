using PaperFlow.Models;
using PaperFlow.Services;

namespace PaperFlow.Tests;

public class RelatorioMovimentoServiceTests : IAsyncLifetime
{
    private static readonly DateTime Referencia = new(2026, 11, 23, 10, 30, 0);

    private SqliteTestDatabase _database = null!;
    private RelatorioMovimentoService _service = null!;

    public Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _service = new RelatorioMovimentoService(_database.Factory);

        var cliente = new ClienteModel
        {
            IdUsuario = 1,
            Nome = "Cliente A",
            Email = "cliente@example.com",
            CPF = "52998224725"
        };
        var categoria = new CategoriaModel { IdCategoria = 1, Nome = "Papel" };
        var produtoA = new ProdutoModel { IdProduto = 1, Nome = "Papel A", IdCategoria = 1 };
        var produtoB = new ProdutoModel { IdProduto = 2, Nome = "Papel B", IdCategoria = 1 };

        var pedido1 = new PedidoModel
        {
            IdPedido = 1,
            IdCliente = 1,
            DataPedido = new DateTime(2026, 11, 22, 10, 0, 0),
            ItensPedido = new List<ItemPedidoModel>
            {
                new() { IdPedido = 1, IdProduto = 1, Quantidade = 2, ValorUnitario = 10 }
            }
        };

        var pedido2 = new PedidoModel
        {
            IdPedido = 2,
            IdCliente = 1,
            DataPedido = new DateTime(2026, 11, 20, 10, 0, 0),
            DataEntrega = new DateTime(2026, 11, 22, 15, 0, 0),
            ItensPedido = new List<ItemPedidoModel>
            {
                new() { IdPedido = 2, IdProduto = 2, Quantidade = 3, ValorUnitario = 5 }
            }
        };

        var pedido3 = new PedidoModel
        {
            IdPedido = 3,
            IdCliente = 1,
            DataPedido = new DateTime(2026, 11, 21, 10, 0, 0),
            ItensPedido = new List<ItemPedidoModel>
            {
                new() { IdPedido = 3, IdProduto = 1, Quantidade = 99, ValorUnitario = 10 }
            }
        };

        var pedido4 = new PedidoModel
        {
            IdPedido = 4,
            IdCliente = 1,
            DataCriacao = new DateTime(2026, 11, 22, 9, 0, 0),
            ItensPedido = new List<ItemPedidoModel>
            {
                new() { IdPedido = 4, IdProduto = 1, Quantidade = 1, ValorUnitario = 10 }
            }
        };

        var pedido5 = new PedidoModel
        {
            IdPedido = 5,
            IdCliente = 1,
            DataPedido = new DateTime(2026, 11, 23, 10, 10, 0),
            ItensPedido = new List<ItemPedidoModel>
            {
                new() { IdPedido = 5, IdProduto = 2, Quantidade = 1, ValorUnitario = 7 }
            }
        };

        return _database.SeedAsync(cliente, categoria, produtoA, produtoB, pedido1, pedido2, pedido3, pedido4, pedido5);
    }

    public Task DisposeAsync() => _database.DisposeAsync().AsTask();

    [Fact]
    public async Task GerarAsync_DeveConsiderarApenasOMovimentoDoDiaAnterior()
    {
        var relatorio = await _service.GerarAsync(Referencia);

        Assert.Equal(Referencia.Date, relatorio.DataReferencia);
        Assert.Equal(new DateTime(2026, 11, 22), relatorio.Inicio);
        Assert.Equal(new DateTime(2026, 11, 23), relatorio.FimExclusivo);
        Assert.Equal(3, relatorio.ResumoGeral.Pedidos);
        Assert.Equal(1, relatorio.ResumoGeral.Finalizados);
        Assert.Equal(1, relatorio.ResumoGeral.Entregues);
        Assert.Equal(1, relatorio.ResumoGeral.EmAberto);
        Assert.Equal(6, relatorio.ResumoGeral.Pacotes);
        Assert.Equal(45, relatorio.ResumoGeral.ValorTotal);
        Assert.DoesNotContain(relatorio.Pedidos, item => item.IdPedido == 3);
    }

    [Fact]
    public async Task GerarAsync_DeveAgruparPorProdutoEClienteComValorHistorico()
    {
        var relatorio = await _service.GerarAsync(Referencia);

        var papelA = Assert.Single(relatorio.PorProduto, item => item.Produto == "Papel A");
        Assert.Equal(3, papelA.Quantidade);
        Assert.Equal(30, papelA.ValorTotal);

        var cliente = Assert.Single(relatorio.PorCliente);
        Assert.Equal("Cliente A", cliente.Cliente);
        Assert.Equal(3, cliente.Pedidos);
        Assert.Equal(45, cliente.ValorTotal);
        Assert.Equal(2, cliente.Produtos.Count);
    }

    [Fact]
    public async Task GerarAsync_ComPeriodoDeIntervalo_DeveUsarJanelaEntreExecucoes()
    {
        var relatorio = await _service.GerarAsync(Referencia, TimeSpan.FromMinutes(30));

        Assert.Equal(new DateTime(2026, 11, 23, 10, 0, 0), relatorio.Inicio);
        Assert.Equal(new DateTime(2026, 11, 23, 10, 30, 0), relatorio.FimExclusivo);
        Assert.Equal(1, relatorio.ResumoGeral.Pedidos);
        Assert.Equal(7, relatorio.ResumoGeral.ValorTotal);
        Assert.Equal(5, Assert.Single(relatorio.Pedidos).IdPedido);
    }

    [Fact]
    public async Task GerarAsync_ComPeriodoDeIntervalo_DeveRenderizarJanelaIntradiariaReal()
    {
        var relatorio = await _service.GerarAsync(Referencia, TimeSpan.FromMinutes(30));
        var html = new RelatorioMovimentoHtmlRenderer().Renderizar(relatorio);

        Assert.Equal(new DateTime(2026, 11, 23, 10, 30, 0), relatorio.FimExclusivo);
        Assert.Equal(1, relatorio.ResumoGeral.Pedidos);
        Assert.Contains("Papel B", html);
        Assert.Contains("#5", html);
        Assert.Contains("(período de 23/11/2026 a 23/11/2026)", html);
    }

    [Fact]
    public async Task GerarAsync_ComJanelaDiaria_DeveRenderizarDiaAnteriorAoLimiteExclusivo()
    {
        var relatorio = await _service.GerarAsync(Referencia);
        var html = new RelatorioMovimentoHtmlRenderer().Renderizar(relatorio);

        Assert.Equal(new DateTime(2026, 11, 23), relatorio.FimExclusivo);
        Assert.Contains("(período de 22/11/2026 a 22/11/2026)", html);
    }

    [Fact]
    public async Task GerarAsync_SemMovimentacao_DeveRetornarResumoZerado()
    {
        var relatorio = await _service.GerarAsync(new DateTime(2026, 11, 25));

        Assert.Equal(0, relatorio.ResumoGeral.Pedidos);
        Assert.Empty(relatorio.Pedidos);
        Assert.Empty(relatorio.PorCliente);
        Assert.Empty(relatorio.PorProduto);
    }
}
