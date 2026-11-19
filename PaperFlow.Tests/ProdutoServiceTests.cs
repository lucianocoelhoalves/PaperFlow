using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class ProdutoServiceTests : IAsyncLifetime
{
    private SqliteTestDatabase _database = null!;
    private ProdutoService _service = null!;

    public Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _service = new ProdutoService(_database.Factory, new ProdutoValidator());
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _database.DisposeAsync().AsTask();

    private static CategoriaModel NovaCategoria(string nome) => new() { Nome = nome };

    private static ProdutoModel NovoProduto(
        string nome,
        int idCategoria,
        int id = 0,
        int estoque = 0,
        double preco = 0,
        CategoriaModel? categoria = null) =>
        new()
        {
            IdProduto = id,
            Nome = nome,
            IdCategoria = idCategoria,
            Estoque = estoque,
            Preco = preco,
            Categoria = categoria!
        };

    private static ClienteModel NovoCliente() =>
        new()
        {
            Nome = "Cliente do pedido",
            Email = "cliente@teste.com",
            Senha = "senha-teste",
            CPF = "12345678901234",
            DataNascimento = new DateTime(1990, 1, 1)
        };

    private async Task<int> SeedCategoriaAsync(string nome = "Categoria")
    {
        var categoria = NovaCategoria(nome);
        await _database.SeedAsync(categoria);
        return categoria.IdCategoria;
    }

    private async Task SeedItemPedidoAsync(int idProduto)
    {
        var cliente = NovoCliente();
        await _database.SeedAsync(cliente);
        var pedido = new PedidoModel { IdCliente = cliente.IdUsuario };
        await _database.SeedAsync(pedido);
        await _database.SeedAsync(new ItemPedidoModel
        {
            IdPedido = pedido.IdPedido,
            IdProduto = idProduto,
            Quantidade = 2,
            ValorUnitario = 10.5
        });
    }

    private async Task<ProdutoModel> ObterProdutoPersistidoAsync(int id)
    {
        await using var context = _database.CreateContext();
        return await context.Produtos.AsNoTracking().SingleAsync(produto => produto.IdProduto == id);
    }

    [Fact]
    public async Task ListarAsync_SemProdutos_DeveRetornarListaVazia()
    {
        var produtos = await _service.ListarAsync();

        Assert.Empty(produtos);
    }

    [Fact]
    public async Task ListarAsync_ComProdutos_DeveRetornarOrdenadoPorNome()
    {
        var idCategoria = await SeedCategoriaAsync();
        await _database.SeedAsync(
            NovoProduto("Zebra", idCategoria),
            NovoProduto("Alfa", idCategoria),
            NovoProduto("Beta", idCategoria));

        var produtos = await _service.ListarAsync();

        Assert.Equal(new[] { "Alfa", "Beta", "Zebra" }, produtos.Select(produto => produto.Nome));
    }

    [Fact]
    public async Task ListarAsync_DeveCarregarCategoriaDoProduto()
    {
        var idCategoria = await SeedCategoriaAsync("Categoria do produto");
        await _database.SeedAsync(NovoProduto("Produto", idCategoria));

        var produto = Assert.Single(await _service.ListarAsync());

        Assert.NotNull(produto.Categoria);
        Assert.Equal(idCategoria, produto.Categoria.IdCategoria);
        Assert.Equal("Categoria do produto", produto.Categoria.Nome);
    }

    [Fact]
    public async Task ListarAsync_SemItensDePedido_DevePermitirExclusao()
    {
        var idCategoria = await SeedCategoriaAsync();
        var produto = NovoProduto("Sem itens", idCategoria);
        produto.PodeExcluir = false;
        await _database.SeedAsync(produto);

        var resultado = Assert.Single(await _service.ListarAsync());

        Assert.True(resultado.PodeExcluir);
        Assert.False(produto.PodeExcluir);
    }

    [Fact]
    public async Task ListarAsync_ComItensDePedido_NaoDevePermitirExclusao()
    {
        var idCategoria = await SeedCategoriaAsync();
        var produto = NovoProduto("Com itens", idCategoria);
        await _database.SeedAsync(produto);
        await SeedItemPedidoAsync(produto.IdProduto);

        var resultado = Assert.Single(await _service.ListarAsync());

        Assert.False(resultado.PodeExcluir);
    }

    [Fact]
    public async Task ObterAsync_IdExistente_DeveRetornarProduto()
    {
        var idCategoria = await SeedCategoriaAsync();
        await _database.SeedAsync(NovoProduto("Existente", idCategoria, estoque: 7, preco: 12.5));
        var id = Assert.Single(await _service.ListarAsync()).IdProduto;

        var produto = await _service.ObterAsync(id);

        Assert.NotNull(produto);
        Assert.Equal(id, produto.IdProduto);
        Assert.Equal("Existente", produto.Nome);
        Assert.Equal(idCategoria, produto.IdCategoria);
        Assert.Equal(7, produto.Estoque);
        Assert.Equal(12.5, produto.Preco);
    }

    [Fact]
    public async Task ObterAsync_IdInexistente_DeveRetornarNull()
    {
        var produto = await _service.ObterAsync(int.MaxValue);

        Assert.Null(produto);
    }

    [Fact]
    public async Task ListarCategoriasAsync_SemCategorias_DeveRetornarListaVazia()
    {
        var categorias = await _service.ListarCategoriasAsync();

        Assert.Empty(categorias);
    }

    [Fact]
    public async Task ListarCategoriasAsync_ComCategorias_DeveRetornarTodas()
    {
        await _database.SeedAsync(NovaCategoria("Primeira"), NovaCategoria("Segunda"));

        var categorias = await _service.ListarCategoriasAsync();

        Assert.Equal(2, categorias.Count);
    }

    [Fact]
    public async Task ListarCategoriasAsync_DeveRetornarOrdenadoPorNome()
    {
        await _database.SeedAsync(
            NovaCategoria("Zebra"),
            NovaCategoria("Alfa"),
            NovaCategoria("Beta"));

        var categorias = await _service.ListarCategoriasAsync();

        Assert.Equal(new[] { "Alfa", "Beta", "Zebra" }, categorias.Select(categoria => categoria.Nome));
    }

    [Theory]
    [InlineData(null, "Informe o nome do produto.")]
    [InlineData("", "Informe o nome do produto.")]
    [InlineData("   ", "Informe o nome do produto.")]
    public async Task SalvarAsync_NomeAusente_DeveRetornarErros(string? nome, string mensagemEsperada)
    {
        var idCategoria = await SeedCategoriaAsync();

        var resultado = await _service.SalvarAsync(NovoProduto(nome!, idCategoria));

        Assert.False(resultado.Success);
        Assert.Equal("Revise os campos destacados.", resultado.Message);
        Assert.Equal(new[] { mensagemEsperada }, resultado.Errors["Nome"]);
        Assert.Empty(await _service.ListarAsync());
    }

    [Fact]
    public async Task SalvarAsync_NomeCom128Caracteres_DeveSalvar()
    {
        var idCategoria = await SeedCategoriaAsync();
        var nome = new string('A', 128);

        var resultado = await _service.SalvarAsync(NovoProduto(nome, idCategoria));

        Assert.True(resultado.Success);
        Assert.Equal(nome, Assert.Single(await _service.ListarAsync()).Nome);
    }

    [Fact]
    public async Task SalvarAsync_NomeCom129Caracteres_DeveRetornarErro()
    {
        var idCategoria = await SeedCategoriaAsync();

        var resultado = await _service.SalvarAsync(NovoProduto(new string('A', 129), idCategoria));

        Assert.False(resultado.Success);
        Assert.Equal(new[] { "O nome deve ter no máximo 128 caracteres." }, resultado.Errors["Nome"]);
        Assert.Empty(await _service.ListarAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task SalvarAsync_IdCategoriaInvalido_DeveRetornarErro(int idCategoria)
    {
        var resultado = await _service.SalvarAsync(NovoProduto("Produto", idCategoria));

        Assert.False(resultado.Success);
        Assert.Equal("Revise os campos destacados.", resultado.Message);
        Assert.Equal(new[] { "Selecione uma categoria." }, resultado.Errors["IdCategoria"]);
        Assert.Empty(await _service.ListarAsync());
    }

    [Fact]
    public async Task SalvarAsync_CategoriaInexistente_DeveRetornarErro()
    {
        var resultado = await _service.SalvarAsync(NovoProduto("Produto", int.MaxValue));

        Assert.False(resultado.Success);
        Assert.Equal("Revise os campos destacados.", resultado.Message);
        Assert.Equal(new[] { "A categoria selecionada não existe." }, resultado.Errors["IdCategoria"]);
        Assert.Empty(await _service.ListarAsync());
    }

    [Fact]
    public async Task SalvarAsync_InclusaoValida_DeveCadastrarComTrim()
    {
        var idCategoria = await SeedCategoriaAsync();
        var produto = NovoProduto("  Produto Novo  ", idCategoria);

        var resultado = await _service.SalvarAsync(produto);

        Assert.True(resultado.Success);
        Assert.Equal("Produto cadastrado com sucesso.", resultado.Message);
        Assert.Empty(resultado.Errors);
        Assert.Equal("Produto Novo", produto.Nome);
        Assert.Equal("Produto Novo", Assert.Single(await _service.ListarAsync()).Nome);
    }

    [Fact]
    public async Task SalvarAsync_Inclusao_DeveIgnorarEstoquePrecoECategoriaInformados()
    {
        var idCategoria = await SeedCategoriaAsync("Categoria válida");
        var produto = NovoProduto(
            "Produto",
            idCategoria,
            estoque: 99,
            preco: 123.45,
            categoria: new CategoriaModel { IdCategoria = int.MaxValue, Nome = "Categoria informada" });

        var resultado = await _service.SalvarAsync(produto);

        Assert.True(resultado.Success);
        var listado = Assert.Single(await _service.ListarAsync());
        var persistido = await ObterProdutoPersistidoAsync(listado.IdProduto);
        Assert.Equal(idCategoria, persistido.IdCategoria);
        Assert.Equal("Categoria válida", listado.Categoria?.Nome);
        Assert.Equal(0, persistido.Estoque);
        Assert.Equal(0d, persistido.Preco);
        Assert.Single(await _service.ListarCategoriasAsync());
    }

    [Fact]
    public async Task SalvarAsync_AlteracaoDeProdutoExistente_DeveAtualizarNomeECategoria()
    {
        var idCategoriaAntiga = await SeedCategoriaAsync("Antiga");
        var idCategoriaNova = await SeedCategoriaAsync("Nova");
        await _database.SeedAsync(NovoProduto("Original", idCategoriaAntiga));
        var id = Assert.Single(await _service.ListarAsync()).IdProduto;

        var resultado = await _service.SalvarAsync(NovoProduto("  Alterado  ", idCategoriaNova, id));

        Assert.True(resultado.Success);
        Assert.Equal("Produto alterado com sucesso.", resultado.Message);
        var persistido = await ObterProdutoPersistidoAsync(id);
        Assert.Equal("Alterado", persistido.Nome);
        Assert.Equal(idCategoriaNova, persistido.IdCategoria);
        Assert.Equal("Nova", Assert.Single(await _service.ListarAsync()).Categoria?.Nome);
    }

    [Fact]
    public async Task SalvarAsync_Alteracao_DevePreservarEstoqueEPreco()
    {
        var idCategoria = await SeedCategoriaAsync();
        var original = NovoProduto("Original", idCategoria, estoque: 10, preco: 50);
        await _database.SeedAsync(original);
        var id = Assert.Single(await _service.ListarAsync()).IdProduto;

        var resultado = await _service.SalvarAsync(
            NovoProduto("Alterado", idCategoria, id, estoque: 99, preco: 123.45));

        Assert.True(resultado.Success);
        var persistido = await ObterProdutoPersistidoAsync(id);
        Assert.Equal("Alterado", persistido.Nome);
        Assert.Equal(10, persistido.Estoque);
        Assert.Equal(50d, persistido.Preco);
    }

    [Fact]
    public async Task SalvarAsync_AlteracaoDeIdInexistente_DeveRetornarErro()
    {
        var idCategoria = await SeedCategoriaAsync();

        var resultado = await _service.SalvarAsync(NovoProduto("Novo", idCategoria, int.MaxValue));

        Assert.False(resultado.Success);
        Assert.Equal("Produto não encontrado.", resultado.Message);
        Assert.Empty(resultado.Errors);
        Assert.Empty(await _service.ListarAsync());
    }

    [Fact]
    public async Task SalvarAsync_FalhaDePersistenciaNaInclusao_DeveRetornarErro()
    {
        var idCategoria = await SeedCategoriaAsync();
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaInsercaoProduto BEFORE INSERT ON \"Produto\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.SalvarAsync(NovoProduto("Produto", idCategoria));

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível salvar o produto.", resultado.Message);
        Assert.Empty(await _service.ListarAsync());
    }

    [Fact]
    public async Task SalvarAsync_FalhaDePersistenciaNaAlteracao_DeveRetornarErro()
    {
        var idCategoria = await SeedCategoriaAsync();
        await _database.SeedAsync(NovoProduto("Original", idCategoria));
        var id = Assert.Single(await _service.ListarAsync()).IdProduto;
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaAlteracaoProduto BEFORE UPDATE ON \"Produto\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.SalvarAsync(NovoProduto("Alterada", idCategoria, id));

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível salvar o produto.", resultado.Message);
        Assert.Equal("Original", (await ObterProdutoPersistidoAsync(id)).Nome);
    }

    [Fact]
    public async Task ExcluirAsync_ProdutoSemItens_DeveExcluir()
    {
        var idCategoria = await SeedCategoriaAsync();
        await _database.SeedAsync(NovoProduto("Descartável", idCategoria));
        var id = Assert.Single(await _service.ListarAsync()).IdProduto;

        var resultado = await _service.ExcluirAsync(id);

        Assert.True(resultado.Success);
        Assert.Equal("Produto excluído com sucesso.", resultado.Message);
        Assert.Empty(await _service.ListarAsync());
    }

    [Fact]
    public async Task ExcluirAsync_ProdutoComItens_DeveBloquear()
    {
        var idCategoria = await SeedCategoriaAsync();
        var produto = NovoProduto("Com itens", idCategoria);
        await _database.SeedAsync(produto);
        await SeedItemPedidoAsync(produto.IdProduto);

        var resultado = await _service.ExcluirAsync(produto.IdProduto);

        Assert.False(resultado.Success);
        Assert.Equal("Não é possível excluir o produto: existem pedidos vinculados.", resultado.Message);
        Assert.Single(await _service.ListarAsync());
    }

    [Fact]
    public async Task ExcluirAsync_ProdutoInexistente_DeveRetornarErro()
    {
        var resultado = await _service.ExcluirAsync(int.MaxValue);

        Assert.False(resultado.Success);
        Assert.Equal("Produto não encontrado.", resultado.Message);
        Assert.Empty(resultado.Errors);
    }

    [Fact]
    public async Task ExcluirAsync_FalhaDePersistencia_DeveRetornarErro()
    {
        var idCategoria = await SeedCategoriaAsync();
        await _database.SeedAsync(NovoProduto("Produto", idCategoria));
        var id = Assert.Single(await _service.ListarAsync()).IdProduto;
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaExclusaoProduto BEFORE DELETE ON \"Produto\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.ExcluirAsync(id);

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível excluir o produto.", resultado.Message);
        Assert.Single(await _service.ListarAsync());
    }
}
