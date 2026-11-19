using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class ClienteServiceTests : IAsyncLifetime
{
    private SqliteTestDatabase _database = null!;
    private ClienteService _service = null!;

    public Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _service = new ClienteService(_database.Factory, new ClienteValidator());
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _database.DisposeAsync().AsTask();

    private static ClienteModel NovoCliente(string nome, int id = 0) =>
        new()
        {
            IdUsuario = id,
            Nome = nome,
            Email = "cliente@teste.com",
            Senha = "senha-teste",
            CPF = "12345678901234",
            DataNascimento = new DateTime(1990, 5, 10)
        };

    private static EnderecoModel NovoEndereco(int id = 1) =>
        new()
        {
            IdEndereco = id,
            Logradouro = "Rua Teste",
            Numero = "10",
            Bairro = "Centro",
            Cidade = "São Paulo",
            Estado = "SP",
            CEP = "01001000"
        };

    private async Task<ClienteModel> ObterClientePersistidoAsync(int id)
    {
        await using var context = _database.CreateContext();
        return await context.Clientes.AsNoTracking().SingleAsync(cliente => cliente.IdUsuario == id);
    }

    [Fact]
    public async Task ListarAsync_SemClientes_DeveRetornarListaVazia()
    {
        var clientes = await _service.ListarAsync();

        Assert.Empty(clientes);
    }

    [Fact]
    public async Task ListarAsync_ComClientes_DeveRetornarOrdenadoPorNome()
    {
        await _database.SeedAsync(
            NovoCliente("Zebra"),
            NovoCliente("Alfa"),
            NovoCliente("Beta"));

        var clientes = await _service.ListarAsync();

        Assert.Equal(new[] { "Alfa", "Beta", "Zebra" }, clientes.Select(cliente => cliente.Nome));
    }

    [Fact]
    public async Task ListarAsync_SemPedidosNemEnderecos_DevePermitirExclusao()
    {
        var cliente = NovoCliente("Sem vínculos");
        cliente.PodeExcluir = false;
        await _database.SeedAsync(cliente);

        var resultado = Assert.Single(await _service.ListarAsync());

        Assert.True(resultado.PodeExcluir);
        Assert.False(cliente.PodeExcluir);
    }

    [Fact]
    public async Task ListarAsync_ComPedidosVinculados_NaoDevePermitirExclusao()
    {
        var cliente = NovoCliente("Com pedidos");
        await _database.SeedAsync(cliente);
        await _database.SeedAsync(new PedidoModel { IdCliente = cliente.IdUsuario });

        var resultado = Assert.Single(await _service.ListarAsync());

        Assert.False(resultado.PodeExcluir);
    }

    [Fact]
    public async Task ListarAsync_ComEnderecosVinculados_NaoDevePermitirExclusao()
    {
        var cliente = NovoCliente("Com endereços");
        cliente.Enderecos.Add(NovoEndereco());
        await _database.SeedAsync(cliente);

        var resultado = Assert.Single(await _service.ListarAsync());

        Assert.False(resultado.PodeExcluir);
    }

    [Fact]
    public async Task ListarAsync_ComPedidosEEnderecos_NaoDevePermitirExclusao()
    {
        var cliente = NovoCliente("Com pedidos e endereços");
        cliente.Enderecos.Add(NovoEndereco());
        await _database.SeedAsync(cliente);
        await _database.SeedAsync(new PedidoModel { IdCliente = cliente.IdUsuario });

        var resultado = Assert.Single(await _service.ListarAsync());

        Assert.False(resultado.PodeExcluir);
    }

    [Fact]
    public async Task ObterAsync_IdExistente_DeveRetornarCliente()
    {
        await _database.SeedAsync(NovoCliente("Existente"));
        var id = Assert.Single(await _service.ListarAsync()).IdUsuario;

        var cliente = await _service.ObterAsync(id);

        Assert.NotNull(cliente);
        Assert.Equal(id, cliente.IdUsuario);
        Assert.Equal("Existente", cliente.Nome);
        Assert.Equal("12345678901234", cliente.CPF);
    }

    [Fact]
    public async Task ObterAsync_IdInexistente_DeveRetornarNull()
    {
        var cliente = await _service.ObterAsync(int.MaxValue);

        Assert.Null(cliente);
    }

    [Theory]
    [InlineData(null, "Informe o nome do cliente.")]
    [InlineData("", "Informe o nome do cliente.")]
    [InlineData("   ", "Informe o nome do cliente.")]
    public async Task SalvarAsync_NomeAusente_DeveRetornarErros(string? nome, string mensagemEsperada)
    {
        var resultado = await _service.SalvarAsync(NovoCliente(nome!), inclusao: true);

        Assert.False(resultado.Success);
        Assert.Equal("Revise os campos destacados.", resultado.Message);
        Assert.Equal(new[] { mensagemEsperada }, resultado.Errors["Nome"]);
        Assert.Empty(await _service.ListarAsync());
    }

    [Fact]
    public async Task SalvarAsync_NomeCom255Caracteres_DeveSalvar()
    {
        var nome = new string('A', 255);

        var resultado = await _service.SalvarAsync(NovoCliente(nome), inclusao: true);

        Assert.True(resultado.Success);
        Assert.Equal(nome, Assert.Single(await _service.ListarAsync()).Nome);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SalvarAsync_NomeCom256Caracteres_DeveRetornarErroIndependenteDeInclusao(bool inclusao)
    {
        var resultado = await _service.SalvarAsync(NovoCliente(new string('A', 256)), inclusao);

        Assert.False(resultado.Success);
        Assert.Equal("Revise os campos destacados.", resultado.Message);
        Assert.Equal(new[] { "O nome deve ter no máximo 255 caracteres." }, resultado.Errors["Nome"]);
        Assert.Empty(await _service.ListarAsync());
    }

    [Fact]
    public async Task SalvarAsync_Inclusao_DeveAplicarTrimEValoresIniciais()
    {
        var resultado = await _service.SalvarAsync(NovoCliente("   Cliente Novo   "), inclusao: true);

        Assert.True(resultado.Success);
        Assert.Equal("Cliente cadastrado com sucesso.", resultado.Message);
        Assert.Empty(resultado.Errors);

        var listado = Assert.Single(await _service.ListarAsync());
        Assert.True(listado.IdUsuario > 0);
        Assert.Equal("Cliente Novo", listado.Nome);

        var persistido = await ObterClientePersistidoAsync(listado.IdUsuario);
        Assert.Equal(string.Empty, persistido.Email);
        Assert.Equal(string.Empty, persistido.CPF);
        Assert.Equal(new DateTime(2000, 1, 1), persistido.DataNascimento);
    }

    [Fact]
    public async Task SalvarAsync_Inclusao_DeveIgnorarValoresInformadosPeloChamador()
    {
        var cliente = NovoCliente("Cliente");
        cliente.Email = "informado@teste.com";
        cliente.CPF = "99999999999999";
        cliente.DataNascimento = new DateTime(1980, 2, 3);

        var resultado = await _service.SalvarAsync(cliente, inclusao: true);

        Assert.True(resultado.Success);
        var id = Assert.Single(await _service.ListarAsync()).IdUsuario;
        var persistido = await ObterClientePersistidoAsync(id);
        Assert.Equal(string.Empty, persistido.Email);
        Assert.Equal(string.Empty, persistido.CPF);
        Assert.Equal(new DateTime(2000, 1, 1), persistido.DataNascimento);
    }

    [Fact]
    public async Task SalvarAsync_AlteracaoDeClienteExistente_DeveAtualizarApenasNome()
    {
        await _database.SeedAsync(NovoCliente("Nome Antigo"));
        var id = Assert.Single(await _service.ListarAsync()).IdUsuario;
        var original = await ObterClientePersistidoAsync(id);

        var alteracao = NovoCliente("  Nome Novo  ", id);
        alteracao.Email = "outro@teste.com";
        alteracao.CPF = "00000000000000";
        alteracao.DataNascimento = new DateTime(1970, 1, 1);

        var resultado = await _service.SalvarAsync(alteracao, inclusao: false);

        Assert.True(resultado.Success);
        Assert.Equal("Cliente alterado com sucesso.", resultado.Message);
        var persistido = await ObterClientePersistidoAsync(id);
        Assert.Equal("Nome Novo", persistido.Nome);
        Assert.Equal(original.Email, persistido.Email);
        Assert.Equal(original.CPF, persistido.CPF);
        Assert.Equal(original.DataNascimento, persistido.DataNascimento);
        Assert.Single(await _service.ListarAsync());
    }

    [Fact]
    public async Task SalvarAsync_AlteracaoDeIdInexistente_DeveRetornarErro()
    {
        var resultado = await _service.SalvarAsync(NovoCliente("Nome Novo", int.MaxValue), inclusao: false);

        Assert.False(resultado.Success);
        Assert.Equal("Cliente não encontrado.", resultado.Message);
        Assert.Empty(resultado.Errors);
        Assert.Empty(await _service.ListarAsync());
    }

    [Fact]
    public async Task SalvarAsync_FalhaDePersistenciaNaInclusao_DeveRetornarErro()
    {
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaInsercaoUsuario BEFORE INSERT ON \"Usuario\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.SalvarAsync(NovoCliente("Cliente"), inclusao: true);

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível salvar o cliente.", resultado.Message);
        Assert.Empty(await _service.ListarAsync());
    }

    [Fact]
    public async Task SalvarAsync_FalhaDePersistenciaNaAlteracao_DeveRetornarErro()
    {
        await _database.SeedAsync(NovoCliente("Original"));
        var id = Assert.Single(await _service.ListarAsync()).IdUsuario;
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaAlteracaoUsuario BEFORE UPDATE ON \"Usuario\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.SalvarAsync(NovoCliente("Alterada", id), inclusao: false);

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível salvar o cliente.", resultado.Message);
        Assert.Equal("Original", (await ObterClientePersistidoAsync(id)).Nome);
    }

    [Fact]
    public async Task ExcluirAsync_ClienteSemVinculos_DeveExcluir()
    {
        await _database.SeedAsync(NovoCliente("Descartável"));
        var id = Assert.Single(await _service.ListarAsync()).IdUsuario;

        var resultado = await _service.ExcluirAsync(id);

        Assert.True(resultado.Success);
        Assert.Equal("Cliente excluído com sucesso.", resultado.Message);
        Assert.Empty(await _service.ListarAsync());
    }

    [Fact]
    public async Task ExcluirAsync_ClienteComPedidos_DeveBloquear()
    {
        var cliente = NovoCliente("Com pedidos");
        await _database.SeedAsync(cliente);
        await _database.SeedAsync(new PedidoModel { IdCliente = cliente.IdUsuario });
        var id = Assert.Single(await _service.ListarAsync()).IdUsuario;

        var resultado = await _service.ExcluirAsync(id);

        Assert.False(resultado.Success);
        Assert.Equal(
            "Não é possível excluir o cliente: existem pedidos ou endereços vinculados.",
            resultado.Message);
        Assert.Single(await _service.ListarAsync());
    }

    [Fact]
    public async Task ExcluirAsync_ClienteComEnderecos_DeveBloquear()
    {
        var cliente = NovoCliente("Com endereços");
        cliente.Enderecos.Add(NovoEndereco());
        await _database.SeedAsync(cliente);
        var id = Assert.Single(await _service.ListarAsync()).IdUsuario;

        var resultado = await _service.ExcluirAsync(id);

        Assert.False(resultado.Success);
        Assert.Equal(
            "Não é possível excluir o cliente: existem pedidos ou endereços vinculados.",
            resultado.Message);
        Assert.Single(await _service.ListarAsync());
    }

    [Fact]
    public async Task ExcluirAsync_ClienteInexistente_DeveRetornarErro()
    {
        var resultado = await _service.ExcluirAsync(int.MaxValue);

        Assert.False(resultado.Success);
        Assert.Equal("Cliente não encontrado.", resultado.Message);
        Assert.Empty(resultado.Errors);
    }

    [Fact]
    public async Task ExcluirAsync_FalhaDePersistencia_DeveRetornarErro()
    {
        await _database.SeedAsync(NovoCliente("Cliente"));
        var id = Assert.Single(await _service.ListarAsync()).IdUsuario;
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaExclusaoUsuario BEFORE DELETE ON \"Usuario\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.ExcluirAsync(id);

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível excluir o cliente.", resultado.Message);
        Assert.Single(await _service.ListarAsync());
    }
}
