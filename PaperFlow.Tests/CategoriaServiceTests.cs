using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class CategoriaServiceTests : IAsyncLifetime
{
    private SqliteTestDatabase _database = null!;
    private CategoriaService _service = null!;

    public Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _service = new CategoriaService(_database.Factory, new CategoriaValidator());
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _database.DisposeAsync().AsTask();

    private static CategoriaModel NovaCategoria(string nome, int id = 0) =>
        new() { IdCategoria = id, Nome = nome };

    private async Task<List<CategoriaModel>> ListarCategoriasAsync()
    {
        await using var context = _database.CreateContext();
        return await context.Categorias.AsNoTracking().ToListAsync();
    }

    [Fact]
    public async Task ListarAsync_SemCategorias_DeveRetornarListaVazia()
    {
        var categorias = await _service.ListarAsync();

        Assert.Empty(categorias);
    }

    [Fact]
    public async Task ListarAsync_ComCategorias_DeveRetornarOrdenadoPorNome()
    {
        await _database.SeedAsync(
            NovaCategoria("Zebra"),
            NovaCategoria("Alfa"),
            NovaCategoria("Beta"));

        var categorias = await _service.ListarAsync();

        Assert.Equal(new[] { "Alfa", "Beta", "Zebra" }, categorias.Select(item => item.Nome));
    }

    [Fact]
    public async Task ListarAsync_SemProdutosVinculados_DevePermitirExclusao()
    {
        var categoria = NovaCategoria("Sem produtos");
        categoria.PodeExcluir = false;
        await _database.SeedAsync(categoria);
        await _database.SeedAsync(new ProdutoModel
        {
            Nome = "Produto",
            IdCategoria = categoria.IdCategoria
        });

        var comProduto = Assert.Single(await _service.ListarAsync());
        Assert.False(comProduto.PodeExcluir);
        Assert.False(categoria.PodeExcluir);

        await _database.ExecuteSqlAsync("DELETE FROM \"Produto\"");

        var semProduto = Assert.Single(await _service.ListarAsync());
        Assert.True(semProduto.PodeExcluir);
    }

    [Fact]
    public async Task ListarAsync_ComProdutosVinculados_NaoDevePermitirExclusao()
    {
        var categoria = NovaCategoria("Com produtos");
        await _database.SeedAsync(categoria);
        await _database.SeedAsync(new ProdutoModel
        {
            Nome = "Produto",
            IdCategoria = categoria.IdCategoria
        });

        var categorias = await _service.ListarAsync();

        Assert.False(Assert.Single(categorias).PodeExcluir);
    }

    [Fact]
    public async Task ObterAsync_IdExistente_DeveRetornarCategoria()
    {
        await _database.SeedAsync(NovaCategoria("Existente"));
        var id = Assert.Single(await ListarCategoriasAsync()).IdCategoria;

        var categoria = await _service.ObterAsync(id);

        Assert.NotNull(categoria);
        Assert.Equal(id, categoria.IdCategoria);
        Assert.Equal("Existente", categoria.Nome);
    }

    [Fact]
    public async Task ObterAsync_IdInexistente_DeveRetornarNull()
    {
        var categoria = await _service.ObterAsync(999);

        Assert.Null(categoria);
    }

    [Theory]
    [InlineData(null, "Informe o nome da categoria.")]
    [InlineData("", "Informe o nome da categoria.")]
    [InlineData("   ", "Informe o nome da categoria.")]
    public async Task SalvarAsync_NomeAusente_DeveRetornarErros(string? nome, string mensagemEsperada)
    {
        var resultado = await _service.SalvarAsync(NovaCategoria(nome!));

        Assert.False(resultado.Success);
        Assert.Equal("Revise os campos destacados.", resultado.Message);
        Assert.Equal(new[] { mensagemEsperada }, resultado.Errors["Nome"]);
        Assert.Empty(await ListarCategoriasAsync());
    }

    [Fact]
    public async Task SalvarAsync_NomeCom128Caracteres_DeveSalvar()
    {
        var nome = new string('A', 128);

        var resultado = await _service.SalvarAsync(NovaCategoria(nome));

        Assert.True(resultado.Success);
        Assert.Equal(nome, Assert.Single(await ListarCategoriasAsync()).Nome);
    }

    [Fact]
    public async Task SalvarAsync_NomeCom129Caracteres_DeveRetornarErro()
    {
        var resultado = await _service.SalvarAsync(NovaCategoria(new string('A', 129)));

        Assert.False(resultado.Success);
        Assert.Equal(new[] { "O nome deve ter no máximo 128 caracteres." }, resultado.Errors["Nome"]);
        Assert.Empty(await ListarCategoriasAsync());
    }

    [Fact]
    public async Task SalvarAsync_InclusaoComNomeValido_DeveAplicarTrim()
    {
        var resultado = await _service.SalvarAsync(NovaCategoria("  Categoria Trimada  "));

        Assert.True(resultado.Success);
        Assert.Equal("Categoria cadastrada com sucesso.", resultado.Message);
        Assert.Empty(resultado.Errors);
        Assert.Equal("Categoria Trimada", Assert.Single(await ListarCategoriasAsync()).Nome);
    }

    [Fact]
    public async Task SalvarAsync_AlteracaoDeCategoriaExistente_DeveAtualizarNome()
    {
        await _database.SeedAsync(NovaCategoria("Nome Antigo"));
        var categoria = Assert.Single(await ListarCategoriasAsync());

        var resultado = await _service.SalvarAsync(
            NovaCategoria("  Nome Novo  ", categoria.IdCategoria));

        Assert.True(resultado.Success);
        Assert.Equal("Categoria alterada com sucesso.", resultado.Message);
        var categorias = await ListarCategoriasAsync();
        Assert.Single(categorias);
        Assert.Equal("Nome Novo", categorias[0].Nome);
    }

    [Fact]
    public async Task SalvarAsync_AlteracaoDeIdInexistente_DeveRetornarErro()
    {
        var resultado = await _service.SalvarAsync(NovaCategoria("Nome Novo", 999));

        Assert.False(resultado.Success);
        Assert.Equal("Categoria não encontrada.", resultado.Message);
        Assert.Empty(resultado.Errors);
        Assert.Empty(await ListarCategoriasAsync());
    }

    [Fact]
    public async Task SalvarAsync_NomeDuplicado_DeveRetornarErro()
    {
        await _database.SeedAsync(NovaCategoria("Categoria Existente"));

        var resultado = await _service.SalvarAsync(NovaCategoria("Categoria Existente"));

        Assert.False(resultado.Success);
        Assert.Equal("Revise os campos destacados.", resultado.Message);
        Assert.Equal(new[] { "Já existe uma categoria com este nome." }, resultado.Errors["Nome"]);
        Assert.Single(await ListarCategoriasAsync());
    }

    [Fact]
    public async Task SalvarAsync_NomeDuplicadoComMaiusculasEMinusculas_DeveRetornarErro()
    {
        await _database.SeedAsync(NovaCategoria("Categoria Existente"));

        var resultado = await _service.SalvarAsync(NovaCategoria("categoria existente"));

        Assert.False(resultado.Success);
        Assert.Equal(new[] { "Já existe uma categoria com este nome." }, resultado.Errors["Nome"]);
        Assert.Single(await ListarCategoriasAsync());
    }

    [Fact]
    public async Task SalvarAsync_NomeDuplicadoComEspacos_DeveRetornarErro()
    {
        await _database.SeedAsync(NovaCategoria("Categoria Existente"));

        var resultado = await _service.SalvarAsync(NovaCategoria("   Categoria Existente   "));

        Assert.False(resultado.Success);
        Assert.Equal(new[] { "Já existe uma categoria com este nome." }, resultado.Errors["Nome"]);
        Assert.Single(await ListarCategoriasAsync());
    }

    [Fact]
    public async Task SalvarAsync_AlteracaoComNomeDeOutraCategoria_DeveRetornarErro()
    {
        await _database.SeedAsync(NovaCategoria("Primeira"), NovaCategoria("Segunda"));
        var categorias = await ListarCategoriasAsync();
        var primeira = categorias.Single(item => item.Nome == "Primeira");

        var resultado = await _service.SalvarAsync(NovaCategoria("Segunda", primeira.IdCategoria));

        Assert.False(resultado.Success);
        Assert.Equal(new[] { "Já existe uma categoria com este nome." }, resultado.Errors["Nome"]);
        Assert.Equal(2, (await ListarCategoriasAsync()).Count);
    }

    [Fact]
    public async Task SalvarAsync_AlteracaoComProprioNome_DevePermitir()
    {
        await _database.SeedAsync(NovaCategoria("Primeira"));
        var categoria = Assert.Single(await ListarCategoriasAsync());

        var resultado = await _service.SalvarAsync(NovaCategoria("Primeira", categoria.IdCategoria));

        Assert.True(resultado.Success);
        Assert.Single(await ListarCategoriasAsync());
    }

    [Fact]
    public async Task ExcluirAsync_CategoriaSemProdutos_DeveExcluir()
    {
        await _database.SeedAsync(NovaCategoria("Descartável"));
        var id = Assert.Single(await ListarCategoriasAsync()).IdCategoria;

        var resultado = await _service.ExcluirAsync(id);

        Assert.True(resultado.Success);
        Assert.Equal("Categoria excluída com sucesso.", resultado.Message);
        Assert.Empty(await ListarCategoriasAsync());
    }

    [Fact]
    public async Task ExcluirAsync_CategoriaComProdutos_DeveBloquear()
    {
        var categoria = NovaCategoria("Com produtos");
        await _database.SeedAsync(categoria);
        await _database.SeedAsync(new ProdutoModel
        {
            Nome = "Produto",
            IdCategoria = categoria.IdCategoria
        });

        var resultado = await _service.ExcluirAsync(categoria.IdCategoria);

        Assert.False(resultado.Success);
        Assert.Equal(
            "Não é possível excluir a categoria: existem produtos vinculados.",
            resultado.Message);
        Assert.Single(await ListarCategoriasAsync());
    }

    [Fact]
    public async Task ExcluirAsync_CategoriaInexistente_DeveRetornarErro()
    {
        var resultado = await _service.ExcluirAsync(999);

        Assert.False(resultado.Success);
        Assert.Equal("Categoria não encontrada.", resultado.Message);
        Assert.Empty(resultado.Errors);
    }

    [Fact]
    public async Task SalvarAsync_FalhaDePersistenciaNaInclusao_DeveRetornarErro()
    {
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaInsercaoCategoria BEFORE INSERT ON \"Categoria\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.SalvarAsync(NovaCategoria("Categoria"));

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível salvar a categoria.", resultado.Message);
        Assert.Empty(await ListarCategoriasAsync());
    }

    [Fact]
    public async Task SalvarAsync_FalhaDePersistenciaNaAlteracao_DeveRetornarErro()
    {
        await _database.SeedAsync(NovaCategoria("Original"));
        var id = Assert.Single(await ListarCategoriasAsync()).IdCategoria;
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaAlteracaoCategoria BEFORE UPDATE ON \"Categoria\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.SalvarAsync(NovaCategoria("Alterada", id));

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível salvar a categoria.", resultado.Message);
        Assert.Equal("Original", Assert.Single(await ListarCategoriasAsync()).Nome);
    }

    [Fact]
    public async Task ExcluirAsync_FalhaDePersistencia_DeveRetornarErro()
    {
        await _database.SeedAsync(NovaCategoria("Categoria"));
        var id = Assert.Single(await ListarCategoriasAsync()).IdCategoria;
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaExclusaoCategoria BEFORE DELETE ON \"Categoria\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.ExcluirAsync(id);

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível excluir a categoria.", resultado.Message);
        Assert.Single(await ListarCategoriasAsync());
    }
}
