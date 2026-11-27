using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class ItemPedidoServiceTests : IAsyncLifetime
{
    private SqliteTestDatabase _database = null!;
    private ItemPedidoService _service = null!;

    public Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _service = new ItemPedidoService(_database.Factory, new ItemPedidoValidator());
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _database.DisposeAsync().AsTask();

    private static ClienteModel NovoCliente() =>
        new()
        {
            Nome = "Cliente",
            Email = "cliente@teste.com",
            Senha = "senha-teste",
            CPF = "12345678901234",
            DataNascimento = new DateTime(1990, 1, 1)
        };

    private static ItemPedidoModel NovoItem(
        int pedidoId,
        int produtoId,
        int quantidade = 1,
        double valorUnitario = 10) =>
        new()
        {
            IdPedido = pedidoId,
            IdProduto = produtoId,
            Quantidade = quantidade,
            ValorUnitario = valorUnitario
        };

    private static SalvarItemPedidoRequest NovoItemRequest(
        int pedidoId,
        int produtoId,
        int quantidade = 1,
        double valorUnitario = 10) =>
        new()
        {
            IdPedido = pedidoId,
            IdProduto = produtoId,
            Quantidade = quantidade,
            ValorUnitario = valorUnitario
        };

    private async Task<int> SeedCategoriaAsync(string nome = "Categoria")
    {
        var categoria = new CategoriaModel { Nome = nome };
        await _database.SeedAsync(categoria);
        return categoria.IdCategoria;
    }

    private async Task<int> SeedClienteAsync()
    {
        var cliente = NovoCliente();
        await _database.SeedAsync(cliente);
        return cliente.IdUsuario;
    }

    private async Task<int> SeedPedidoAsync(
        int clienteId,
        double valorTotal = 0,
        DateTime? dataPedido = null)
    {
        var pedido = new PedidoModel
        {
            IdCliente = clienteId,
            ValorTotal = valorTotal,
            DataPedido = dataPedido
        };
        await _database.SeedAsync(pedido);
        return pedido.IdPedido;
    }

    private async Task<int> SeedProdutoAsync(string nome, int idCategoria, double preco = 10)
    {
        var produto = new ProdutoModel
        {
            Nome = nome,
            IdCategoria = idCategoria,
            Preco = preco
        };
        await _database.SeedAsync(produto);
        return produto.IdProduto;
    }

    private async Task<PedidoModel> ObterPedidoPersistidoAsync(int id)
    {
        await using var context = _database.CreateContext();
        return await context.Pedidos.AsNoTracking().SingleAsync(pedido => pedido.IdPedido == id);
    }

    private async Task<List<ItemPedidoModel>> ObterItensPersistidosAsync(int pedidoId)
    {
        await using var context = _database.CreateContext();
        return await context.ItensPedidos
            .AsNoTracking()
            .Where(item => item.IdPedido == pedidoId)
            .ToListAsync();
    }

    [Fact]
    public async Task ListarAsync_PedidoSemItens_DeveRetornarListaVazia()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);

        var itens = await _service.ListarAsync(pedidoId);

        Assert.Empty(itens);
    }

    [Fact]
    public async Task ListarAsync_PedidoInexistente_DeveRetornarListaVazia()
    {
        var itens = await _service.ListarAsync(int.MaxValue);

        Assert.Empty(itens);
    }

    [Fact]
    public async Task ListarAsync_ComMultiplosItens_DeveRetornarOrdenadoPorNomeDoProduto()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);
        var idCategoria = await SeedCategoriaAsync();
        var produtoZebra = await SeedProdutoAsync("Zebra", idCategoria);
        var produtoAlfa = await SeedProdutoAsync("Alfa", idCategoria);
        await _database.SeedAsync(
            NovoItem(pedidoId, produtoZebra),
            NovoItem(pedidoId, produtoAlfa));

        var itens = await _service.ListarAsync(pedidoId);

        Assert.Equal(
            new[] { produtoAlfa, produtoZebra },
            itens.Select(item => item.IdProduto));
    }

    [Fact]
    public async Task ListarAsync_DeveCarregarProdutoDeCadaItem()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria, preco: 12.5);
        await _database.SeedAsync(NovoItem(pedidoId, produtoId, quantidade: 3, valorUnitario: 4));

        var item = Assert.Single(await _service.ListarAsync(pedidoId));

        Assert.NotNull(item.Produto);
        Assert.Equal(produtoId, item.Produto.IdProduto);
        Assert.Equal("Produto", item.Produto.Nome);
        Assert.Equal(12.5, item.Produto.Preco);
        Assert.Equal(12, item.ValorItem);
    }

    [Fact]
    public async Task ObterAsync_ChaveCompostaExistente_DeveRetornarItemComProduto()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);
        await _database.SeedAsync(NovoItem(pedidoId, produtoId, quantidade: 2, valorUnitario: 7.5));

        var item = await _service.ObterAsync(pedidoId, produtoId);

        Assert.NotNull(item);
        Assert.Equal(pedidoId, item.IdPedido);
        Assert.Equal(produtoId, item.IdProduto);
        Assert.Equal(2, item.Quantidade);
        Assert.Equal(7.5, item.ValorUnitario);
        Assert.Equal(15, item.ValorItem);
        Assert.NotNull(item.Produto);
        Assert.Equal("Produto", item.Produto.Nome);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ObterAsync_ChaveCompostaInexistente_DeveRetornarNull(
        bool pedidoValido,
        bool produtoValido)
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);
        await _database.SeedAsync(NovoItem(pedidoId, produtoId));
        var pedidoBuscado = pedidoValido ? pedidoId : int.MaxValue;
        var produtoBuscado = produtoValido ? produtoId : int.MaxValue;

        var item = await _service.ObterAsync(pedidoBuscado, produtoBuscado);

        Assert.Null(item);
    }

    [Fact]
    public async Task ListarProdutosAsync_SemProdutos_DeveRetornarListaVazia()
    {
        var produtos = await _service.ListarProdutosAsync();

        Assert.Empty(produtos);
    }

    [Fact]
    public async Task ListarProdutosAsync_ComProdutos_DeveRetornarTodos()
    {
        var idCategoria = await SeedCategoriaAsync();
        await SeedProdutoAsync("Primeiro", idCategoria);
        await SeedProdutoAsync("Segundo", idCategoria);

        var produtos = await _service.ListarProdutosAsync();

        Assert.Equal(2, produtos.Count);
    }

    [Fact]
    public async Task ListarProdutosAsync_DeveRetornarOrdenadoPorNome()
    {
        var idCategoria = await SeedCategoriaAsync();
        await SeedProdutoAsync("Zebra", idCategoria);
        await SeedProdutoAsync("Alfa", idCategoria);
        await SeedProdutoAsync("Beta", idCategoria);

        var produtos = await _service.ListarProdutosAsync();

        Assert.Equal(new[] { "Alfa", "Beta", "Zebra" }, produtos.Select(produto => produto.Nome));
    }

    [Theory]
    [InlineData(nameof(SalvarItemPedidoRequest.IdPedido), 0, "Pedido não informado.")]
    [InlineData(nameof(SalvarItemPedidoRequest.IdPedido), -1, "Pedido não informado.")]
    [InlineData(nameof(SalvarItemPedidoRequest.IdProduto), 0, "Selecione um produto.")]
    [InlineData(nameof(SalvarItemPedidoRequest.IdProduto), -1, "Selecione um produto.")]
    [InlineData(nameof(SalvarItemPedidoRequest.Quantidade), 0, "A quantidade deve ser maior que zero.")]
    [InlineData(nameof(SalvarItemPedidoRequest.Quantidade), -1, "A quantidade deve ser maior que zero.")]
    public async Task SalvarAsync_CampoInteiroInvalido_DeveRetornarErro(
        string campo,
        int valor,
        string mensagemEsperada)
    {
        var item = NovoItemRequest(1, 1);
        switch (campo)
        {
            case nameof(SalvarItemPedidoRequest.IdPedido):
                item.IdPedido = valor;
                break;
            case nameof(SalvarItemPedidoRequest.IdProduto):
                item.IdProduto = valor;
                break;
            case nameof(SalvarItemPedidoRequest.Quantidade):
                item.Quantidade = valor;
                break;
        }

        var resultado = await _service.SalvarAsync(item);

        Assert.False(resultado.Success);
        Assert.Equal("Revise os campos destacados.", resultado.Message);
        Assert.Equal(new[] { mensagemEsperada }, resultado.Errors[campo]);
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(-1d)]
    public async Task SalvarAsync_ValorUnitarioInvalido_DeveRetornarErro(double valor)
    {
        var resultado = await _service.SalvarAsync(NovoItemRequest(1, 1, valorUnitario: valor));

        Assert.False(resultado.Success);
        Assert.Equal(
            new[] { "O valor unitário deve ser maior que zero." },
            resultado.Errors[nameof(SalvarItemPedidoRequest.ValorUnitario)]);
    }

    [Fact]
    public async Task SalvarAsync_PedidoInexistente_DeveRetornarErro()
    {
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);

        var resultado = await _service.SalvarAsync(NovoItemRequest(int.MaxValue, produtoId));

        Assert.False(resultado.Success);
        Assert.Equal("Pedido não encontrado.", resultado.Message);
        Assert.Empty(resultado.Errors);
    }

    [Fact]
    public async Task SalvarAsync_PedidoFechado_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, dataPedido: new DateTime(2026, 11, 23));
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);

        var resultado = await _service.SalvarAsync(NovoItemRequest(pedidoId, produtoId));

        Assert.False(resultado.Success);
        Assert.Equal("Não é possível alterar itens de um pedido fechado.", resultado.Message);
        Assert.Empty(await ObterItensPersistidosAsync(pedidoId));
    }

    [Fact]
    public async Task SalvarAsync_ProdutoInexistente_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, valorTotal: 999);

        var resultado = await _service.SalvarAsync(NovoItemRequest(pedidoId, int.MaxValue));

        Assert.False(resultado.Success);
        Assert.Equal("Revise os campos destacados.", resultado.Message);
        Assert.Equal(
            new[] { "Produto não encontrado." },
            resultado.Errors[nameof(SalvarItemPedidoRequest.IdProduto)]);
        Assert.Empty(await ObterItensPersistidosAsync(pedidoId));
        Assert.Equal(999, (await ObterPedidoPersistidoAsync(pedidoId)).ValorTotal);
    }

    [Fact]
    public async Task SalvarAsync_InclusaoValida_DevePersistirItemERecalcularTotal()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, valorTotal: 999);
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);

        var resultado = await _service.SalvarAsync(
            NovoItemRequest(pedidoId, produtoId, quantidade: 3, valorUnitario: 10.5));

        Assert.True(resultado.Success);
        Assert.Equal("Item adicionado ao pedido com sucesso.", resultado.Message);
        Assert.Empty(resultado.Errors);
        var item = Assert.Single(await ObterItensPersistidosAsync(pedidoId));
        Assert.Equal(pedidoId, item.IdPedido);
        Assert.Equal(produtoId, item.IdProduto);
        Assert.Equal(3, item.Quantidade);
        Assert.Equal(10.5, item.ValorUnitario);
        Assert.Equal(31.5, (await ObterPedidoPersistidoAsync(pedidoId)).ValorTotal);
    }

    [Fact]
    public async Task SalvarAsync_AlteracaoDeItemExistente_DeveAtualizarERecalcularTotal()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, valorTotal: 999);
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);
        await _database.SeedAsync(NovoItem(pedidoId, produtoId, quantidade: 1, valorUnitario: 10));

        var resultado = await _service.SalvarAsync(
            NovoItemRequest(pedidoId, produtoId, quantidade: 2, valorUnitario: 20));

        Assert.True(resultado.Success);
        Assert.Equal("Item alterado com sucesso.", resultado.Message);
        var item = Assert.Single(await ObterItensPersistidosAsync(pedidoId));
        Assert.Equal(2, item.Quantidade);
        Assert.Equal(20, item.ValorUnitario);
        Assert.Equal(40, (await ObterPedidoPersistidoAsync(pedidoId)).ValorTotal);
    }

    [Fact]
    public async Task SalvarAsync_FalhaNaInsercao_DeveRetornarErroESemPersistencia()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, valorTotal: 999);
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaInsercaoItem BEFORE INSERT ON \"ItemPedido\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.SalvarAsync(NovoItemRequest(pedidoId, produtoId));

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível salvar o item.", resultado.Message);
        Assert.Empty(await ObterItensPersistidosAsync(pedidoId));
        Assert.Equal(999, (await ObterPedidoPersistidoAsync(pedidoId)).ValorTotal);
    }

    [Fact]
    public async Task SalvarAsync_FalhaNoSegundoSaveChanges_DeveReverterInsercaoETotal()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, valorTotal: 999);
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaAtualizacaoPedidoSalvar BEFORE UPDATE ON \"Pedido\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.SalvarAsync(NovoItemRequest(pedidoId, produtoId, quantidade: 3));

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível salvar o item.", resultado.Message);
        Assert.Empty(await ObterItensPersistidosAsync(pedidoId));
        Assert.Equal(999, (await ObterPedidoPersistidoAsync(pedidoId)).ValorTotal);
    }

    [Fact]
    public async Task ExcluirAsync_ItemNaoUltimo_DeveRemoverERecalcularTotal()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, valorTotal: 999);
        var idCategoria = await SeedCategoriaAsync();
        var produtoUm = await SeedProdutoAsync("Um", idCategoria);
        var produtoDois = await SeedProdutoAsync("Dois", idCategoria);
        await _database.SeedAsync(
            NovoItem(pedidoId, produtoUm, quantidade: 1, valorUnitario: 10),
            NovoItem(pedidoId, produtoDois, quantidade: 2, valorUnitario: 20));

        var resultado = await _service.ExcluirAsync(pedidoId, produtoUm);

        Assert.True(resultado.Success);
        Assert.Equal("Item removido do pedido com sucesso.", resultado.Message);
        var itens = await ObterItensPersistidosAsync(pedidoId);
        Assert.Equal(new[] { produtoDois }, itens.Select(item => item.IdProduto));
        Assert.Equal(40, (await ObterPedidoPersistidoAsync(pedidoId)).ValorTotal);
    }

    [Fact]
    public async Task ExcluirAsync_PedidoFechado_DeveBloquear()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, valorTotal: 999, dataPedido: new DateTime(2026, 11, 23));
        var idCategoria = await SeedCategoriaAsync();
        var produtoUm = await SeedProdutoAsync("Um", idCategoria);
        var produtoDois = await SeedProdutoAsync("Dois", idCategoria);
        await _database.SeedAsync(
            NovoItem(pedidoId, produtoUm),
            NovoItem(pedidoId, produtoDois));

        var resultado = await _service.ExcluirAsync(pedidoId, produtoUm);

        Assert.False(resultado.Success);
        Assert.Equal("Não é possível excluir itens de um pedido fechado.", resultado.Message);
        Assert.Equal(2, (await ObterItensPersistidosAsync(pedidoId)).Count);
        Assert.Equal(999, (await ObterPedidoPersistidoAsync(pedidoId)).ValorTotal);
    }

    [Fact]
    public async Task ExcluirAsync_UltimoItem_DeveBloquear()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, valorTotal: 999);
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);
        await _database.SeedAsync(NovoItem(pedidoId, produtoId));

        var resultado = await _service.ExcluirAsync(pedidoId, produtoId);

        Assert.False(resultado.Success);
        Assert.Equal(
            "Não é possível remover o último item do pedido. Adicione pelo menos um item antes de remover este.",
            resultado.Message);
        Assert.Single(await ObterItensPersistidosAsync(pedidoId));
        Assert.Equal(999, (await ObterPedidoPersistidoAsync(pedidoId)).ValorTotal);
    }

    [Fact]
    public async Task ExcluirAsync_ItemInexistente_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, valorTotal: 999);
        var idCategoria = await SeedCategoriaAsync();
        var produtoUm = await SeedProdutoAsync("Um", idCategoria);
        var produtoDois = await SeedProdutoAsync("Dois", idCategoria);
        var produtoTres = await SeedProdutoAsync("Tres", idCategoria);
        await _database.SeedAsync(
            NovoItem(pedidoId, produtoUm),
            NovoItem(pedidoId, produtoDois));

        var resultado = await _service.ExcluirAsync(pedidoId, produtoTres);

        Assert.False(resultado.Success);
        Assert.Equal("Item não encontrado.", resultado.Message);
        Assert.Empty(resultado.Errors);
        Assert.Equal(2, (await ObterItensPersistidosAsync(pedidoId)).Count);
    }

    [Fact]
    public async Task ExcluirAsync_ItemInexistenteComUmItem_DeveBloquearComoUltimoItem()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, valorTotal: 999);
        var idCategoria = await SeedCategoriaAsync();
        var produtoUm = await SeedProdutoAsync("Um", idCategoria);
        var produtoDois = await SeedProdutoAsync("Dois", idCategoria);
        await _database.SeedAsync(NovoItem(pedidoId, produtoUm));

        var resultado = await _service.ExcluirAsync(pedidoId, produtoDois);

        Assert.False(resultado.Success);
        Assert.Equal(
            "Não é possível remover o último item do pedido. Adicione pelo menos um item antes de remover este.",
            resultado.Message);
        Assert.Single(await ObterItensPersistidosAsync(pedidoId));
    }

    [Fact]
    public async Task ExcluirAsync_PedidoInexistente_DeveRetornarErro()
    {
        var resultado = await _service.ExcluirAsync(int.MaxValue, 1);

        Assert.False(resultado.Success);
        Assert.Equal("Pedido não encontrado.", resultado.Message);
        Assert.Empty(resultado.Errors);
    }

    [Fact]
    public async Task ExcluirAsync_FalhaNaExclusao_DeveRetornarErroESemPersistencia()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, valorTotal: 999);
        var idCategoria = await SeedCategoriaAsync();
        var produtoUm = await SeedProdutoAsync("Um", idCategoria);
        var produtoDois = await SeedProdutoAsync("Dois", idCategoria);
        await _database.SeedAsync(
            NovoItem(pedidoId, produtoUm),
            NovoItem(pedidoId, produtoDois));
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaExclusaoItem BEFORE DELETE ON \"ItemPedido\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.ExcluirAsync(pedidoId, produtoUm);

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível remover o item.", resultado.Message);
        Assert.Equal(2, (await ObterItensPersistidosAsync(pedidoId)).Count);
        Assert.Equal(999, (await ObterPedidoPersistidoAsync(pedidoId)).ValorTotal);
    }

    [Fact]
    public async Task ExcluirAsync_FalhaNoSegundoSaveChanges_DeveReverterExclusaoETotal()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, valorTotal: 999);
        var idCategoria = await SeedCategoriaAsync();
        var produtoUm = await SeedProdutoAsync("Um", idCategoria);
        var produtoDois = await SeedProdutoAsync("Dois", idCategoria);
        await _database.SeedAsync(
            NovoItem(pedidoId, produtoUm),
            NovoItem(pedidoId, produtoDois));
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaAtualizacaoPedidoExcluir BEFORE UPDATE ON \"Pedido\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.ExcluirAsync(pedidoId, produtoUm);

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível remover o item.", resultado.Message);
        Assert.Equal(2, (await ObterItensPersistidosAsync(pedidoId)).Count);
        Assert.Equal(999, (await ObterPedidoPersistidoAsync(pedidoId)).ValorTotal);
    }

    [Fact]
    public async Task SalvarAsync_OutraExcecaoNpgsql_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);
        var produtoId = await SeedProdutoAsync("Produto", await SeedCategoriaAsync());
        var servico = CriarServicoComFalha(new NpgsqlException("falha não relacionada"));

        await Assert.ThrowsAsync<NpgsqlException>(() => servico.SalvarAsync(NovoItemRequest(pedidoId, produtoId)));
    }

    [Fact]
    public async Task SalvarAsync_NpgsqlEncapsuladaEmDbUpdateException_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);
        var produtoId = await SeedProdutoAsync("Produto", await SeedCategoriaAsync());
        var servico = CriarServicoComFalha(NpgsqlEncapsulada());

        await Assert.ThrowsAsync<DbUpdateException>(() => servico.SalvarAsync(NovoItemRequest(pedidoId, produtoId)));
    }

    [Fact]
    public async Task ExcluirAsync_OutraExcecaoNpgsql_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);
        var idCategoria = await SeedCategoriaAsync();
        var produtoUm = await SeedProdutoAsync("Um", idCategoria);
        var produtoDois = await SeedProdutoAsync("Dois", idCategoria);
        await _database.SeedAsync(
            NovoItem(pedidoId, produtoUm),
            NovoItem(pedidoId, produtoDois));
        var servico = CriarServicoComFalha(new NpgsqlException("falha não relacionada"));

        await Assert.ThrowsAsync<NpgsqlException>(() => servico.ExcluirAsync(pedidoId, produtoUm));
    }

    [Fact]
    public async Task ExcluirAsync_NpgsqlEncapsuladaEmDbUpdateException_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);
        var idCategoria = await SeedCategoriaAsync();
        var produtoUm = await SeedProdutoAsync("Um", idCategoria);
        var produtoDois = await SeedProdutoAsync("Dois", idCategoria);
        await _database.SeedAsync(
            NovoItem(pedidoId, produtoUm),
            NovoItem(pedidoId, produtoDois));
        var servico = CriarServicoComFalha(NpgsqlEncapsulada());

        await Assert.ThrowsAsync<DbUpdateException>(() => servico.ExcluirAsync(pedidoId, produtoUm));
    }

    [Fact]
    public async Task SalvarAsync_OperationCanceledException_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);
        var produtoId = await SeedProdutoAsync("Produto", await SeedCategoriaAsync());
        var servico = CriarServicoComFalha(new OperationCanceledException("cancelamento solicitado"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => servico.SalvarAsync(NovoItemRequest(pedidoId, produtoId)));
    }

    [Fact]
    public async Task ExcluirAsync_TaskCanceledException_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);
        var idCategoria = await SeedCategoriaAsync();
        var produtoUm = await SeedProdutoAsync("Um", idCategoria);
        var produtoDois = await SeedProdutoAsync("Dois", idCategoria);
        await _database.SeedAsync(
            NovoItem(pedidoId, produtoUm),
            NovoItem(pedidoId, produtoDois));
        var servico = CriarServicoComFalha(new TaskCanceledException());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => servico.ExcluirAsync(pedidoId, produtoUm));
    }

    private static DbUpdateException NpgsqlEncapsulada() =>
        new("falha de persistência", new NpgsqlException("falha não relacionada"));

    private ItemPedidoService CriarServicoComFalha(Exception excecao)
    {
        var fabrica = new FabricaComInterceptadorItem(_database.Options, new InterceptadorFalhaItem(excecao));
        return new ItemPedidoService(fabrica, new ItemPedidoValidator());
    }

    private sealed class FabricaComInterceptadorItem : IDbContextFactory<PaperFlowContext>
    {
        private readonly DbContextOptions<PaperFlowContext> _options;

        public FabricaComInterceptadorItem(DbContextOptions<PaperFlowContext> options, IInterceptor interceptor)
        {
            _options = new DbContextOptionsBuilder<PaperFlowContext>(options)
                .ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
                .AddInterceptors(interceptor)
                .Options;
        }

        public PaperFlowContext CreateDbContext() => new(_options);

        public Task<PaperFlowContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class InterceptadorFalhaItem : ISaveChangesInterceptor, IQueryExpressionInterceptor
    {
        private readonly Exception _excecao;

        public InterceptadorFalhaItem(Exception excecao) => _excecao = excecao;

        public Expression QueryCompilationStarting(
            Expression queryExpression,
            QueryExpressionEventData eventData) => throw _excecao;
    }
}
