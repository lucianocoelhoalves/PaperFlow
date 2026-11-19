using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class EnderecoServiceTests : IAsyncLifetime
{
    private SqliteTestDatabase _database = null!;
    private EnderecoService _service = null!;

    public Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _service = new EnderecoService(_database.Factory, new EnderecoValidator());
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

    private static EnderecoModel NovoEndereco(
        int id = 0,
        bool selecionado = false,
        string? cep = null,
        string? estado = null,
        string? logradouro = null,
        string? numero = null,
        string? bairro = null,
        string? cidade = null) =>
        new()
        {
            IdEndereco = id,
            Selecionado = selecionado,
            CEP = cep ?? "80000-000",
            Estado = estado ?? "PR",
            Logradouro = logradouro ?? "Rua das Flores",
            Numero = numero ?? "123",
            Bairro = bairro ?? "Centro",
            Cidade = cidade ?? "Curitiba",
            Complemento = "Apto 10",
            Referencia = "Próximo ao parque"
        };

    private async Task<int> SeedClienteAsync(params EnderecoModel[] enderecos)
    {
        var cliente = NovoCliente();
        foreach (var endereco in enderecos)
        {
            cliente.Enderecos.Add(endereco);
        }

        await _database.SeedAsync(cliente);
        return cliente.IdUsuario;
    }

    private async Task AdicionarEnderecoAsync(int clienteId, EnderecoModel endereco)
    {
        await using var context = _database.CreateContext();
        var cliente = await context.Clientes
            .Include(item => item.Enderecos)
            .SingleAsync(item => item.IdUsuario == clienteId);
        cliente.Enderecos.Add(endereco);
        await context.SaveChangesAsync();
    }

    private async Task<List<EnderecoModel>> ListarEnderecosPersistidosAsync(int clienteId)
    {
        await using var context = _database.CreateContext();
        var cliente = await context.Clientes
            .AsNoTracking()
            .Include(item => item.Enderecos)
            .SingleAsync(item => item.IdUsuario == clienteId);
        return cliente.Enderecos.OrderBy(item => item.IdEndereco).ToList();
    }

    [Fact]
    public async Task ListarAsync_ClienteSemEnderecos_DeveRetornarListaVazia()
    {
        var clienteId = await SeedClienteAsync();

        var enderecos = await _service.ListarAsync(clienteId);

        Assert.Empty(enderecos);
    }

    [Fact]
    public async Task ListarAsync_ClienteInexistente_DeveRetornarListaVazia()
    {
        var enderecos = await _service.ListarAsync(int.MaxValue);

        Assert.Empty(enderecos);
    }

    [Fact]
    public async Task ListarAsync_ComMultiplosEnderecos_DeveOrdenarPorIdEPreservarSelecao()
    {
        var clienteId = await SeedClienteAsync(
            NovoEndereco(id: 3),
            NovoEndereco(id: 1),
            NovoEndereco(id: 2, selecionado: true));

        var enderecos = await _service.ListarAsync(clienteId);

        Assert.Equal(new[] { 1, 2, 3 }, enderecos.Select(item => item.IdEndereco));
        Assert.Equal(new[] { false, true, false }, enderecos.Select(item => item.Selecionado));
    }

    [Fact]
    public async Task ObterClienteAsync_IdExistente_DeveRetornarClienteComEnderecos()
    {
        var clienteId = await SeedClienteAsync(NovoEndereco(id: 1), NovoEndereco(id: 2));

        var cliente = await _service.ObterClienteAsync(clienteId);

        Assert.NotNull(cliente);
        Assert.Equal(clienteId, cliente.IdUsuario);
        Assert.Equal("Cliente", cliente.Nome);
        Assert.Equal(2, cliente.Enderecos.Count);
    }

    [Fact]
    public async Task ObterClienteAsync_IdInexistente_DeveRetornarNull()
    {
        var cliente = await _service.ObterClienteAsync(int.MaxValue);

        Assert.Null(cliente);
    }

    [Fact]
    public async Task ObterAsync_EnderecoExistente_DeveRetornarEndereco()
    {
        var clienteId = await SeedClienteAsync(NovoEndereco(id: 1, selecionado: true));

        var endereco = await _service.ObterAsync(clienteId, 1);

        Assert.NotNull(endereco);
        Assert.Equal(1, endereco.IdEndereco);
        Assert.Equal("Rua das Flores", endereco.Logradouro);
        Assert.Equal("123", endereco.Numero);
        Assert.Equal("Apto 10", endereco.Complemento);
        Assert.Equal("Centro", endereco.Bairro);
        Assert.Equal("Curitiba", endereco.Cidade);
        Assert.Equal("PR", endereco.Estado);
        Assert.Equal("80000-000", endereco.CEP);
        Assert.Equal("Próximo ao parque", endereco.Referencia);
        Assert.True(endereco.Selecionado);
        Assert.Equal(
            "Rua das Flores, 123 Apto 10, Centro, Curitiba, PR, CEP 80000-000",
            endereco.EnderecoCompleto);
    }

    [Fact]
    public async Task ObterAsync_EnderecoInexistente_DeveRetornarNull()
    {
        var clienteId = await SeedClienteAsync(NovoEndereco(id: 1));

        var endereco = await _service.ObterAsync(clienteId, int.MaxValue);

        Assert.Null(endereco);
    }

    [Theory]
    [InlineData("12345678", "12345-678")]
    [InlineData("123.456-78", "12345-678")]
    [InlineData("12345-678", "12345-678")]
    [InlineData("1234567", "1234567")]
    [InlineData("123456789", "123456789")]
    [InlineData("", "")]
    [InlineData("ABC", "ABC")]
    [InlineData(null, null)]
    public void NormalizarCep_DeveAplicarRegraAtual(string? cep, string? esperado)
    {
        var resultado = _service.NormalizarCep(cep!);

        Assert.Equal(esperado, resultado);
    }

    [Theory]
    [InlineData(nameof(EnderecoModel.Logradouro), null, "Informe o logradouro.")]
    [InlineData(nameof(EnderecoModel.Logradouro), "", "Informe o logradouro.")]
    [InlineData(nameof(EnderecoModel.Numero), null, "Informe o número.")]
    [InlineData(nameof(EnderecoModel.Numero), "", "Informe o número.")]
    [InlineData(nameof(EnderecoModel.Bairro), null, "Informe o bairro.")]
    [InlineData(nameof(EnderecoModel.Bairro), "", "Informe o bairro.")]
    [InlineData(nameof(EnderecoModel.Cidade), null, "Informe a cidade.")]
    [InlineData(nameof(EnderecoModel.Cidade), "", "Informe a cidade.")]
    [InlineData(nameof(EnderecoModel.Estado), null, "Informe o estado.")]
    [InlineData(nameof(EnderecoModel.Estado), "", "Informe o estado.")]
    [InlineData(nameof(EnderecoModel.CEP), null, "Informe o CEP.")]
    [InlineData(nameof(EnderecoModel.CEP), "", "Informe o CEP.")]
    public async Task SalvarAsync_CampoObrigatorioAusente_DeveRetornarErros(
        string campo,
        string? valor,
        string mensagemEsperada)
    {
        var endereco = NovoEndereco();
        switch (campo)
        {
            case nameof(EnderecoModel.Logradouro):
                endereco.Logradouro = valor!;
                break;
            case nameof(EnderecoModel.Numero):
                endereco.Numero = valor!;
                break;
            case nameof(EnderecoModel.Bairro):
                endereco.Bairro = valor!;
                break;
            case nameof(EnderecoModel.Cidade):
                endereco.Cidade = valor!;
                break;
            case nameof(EnderecoModel.Estado):
                endereco.Estado = valor!;
                break;
            case nameof(EnderecoModel.CEP):
                endereco.CEP = valor!;
                break;
        }

        var resultado = await _service.SalvarAsync(int.MaxValue, endereco);

        Assert.False(resultado.Success);
        Assert.Equal("Revise os campos destacados.", resultado.Message);
        Assert.Equal(new[] { mensagemEsperada }, resultado.Errors[campo]);
    }

    [Theory]
    [InlineData("A")]
    [InlineData("ABC")]
    [InlineData("1A")]
    public async Task SalvarAsync_EstadoInvalido_DeveRetornarErro(string estado)
    {
        var clienteId = await SeedClienteAsync();

        var resultado = await _service.SalvarAsync(clienteId, NovoEndereco(estado: estado));

        Assert.False(resultado.Success);
        Assert.Equal(
            new[] { "Informe a sigla do estado com 2 letras." },
            resultado.Errors[nameof(EnderecoModel.Estado)]);
        Assert.Empty(await _service.ListarAsync(clienteId));
    }

    [Theory]
    [InlineData("8000000")]
    [InlineData("800000000")]
    [InlineData("8000A-000")]
    public async Task SalvarAsync_CEPInvalido_DeveRetornarErro(string cep)
    {
        var clienteId = await SeedClienteAsync();

        var resultado = await _service.SalvarAsync(clienteId, NovoEndereco(cep: cep));

        Assert.False(resultado.Success);
        Assert.Equal(
            new[] { "Informe um CEP válido com 8 dígitos." },
            resultado.Errors[nameof(EnderecoModel.CEP)]);
        Assert.Empty(await _service.ListarAsync(clienteId));
    }

    [Fact]
    public async Task SalvarAsync_ClienteInexistente_DeveRetornarErro()
    {
        var resultado = await _service.SalvarAsync(int.MaxValue, NovoEndereco());

        Assert.False(resultado.Success);
        Assert.Equal("Cliente não encontrado.", resultado.Message);
        Assert.Empty(resultado.Errors);
    }

    [Fact]
    public async Task SalvarAsync_PrimeiroEndereco_DeveGerarIdUmESelecionar()
    {
        var clienteId = await SeedClienteAsync();

        var resultado = await _service.SalvarAsync(clienteId, NovoEndereco(selecionado: false));

        Assert.True(resultado.Success);
        Assert.Equal("Endereço cadastrado com sucesso.", resultado.Message);
        var persistido = Assert.Single(await ListarEnderecosPersistidosAsync(clienteId));
        Assert.Equal(1, persistido.IdEndereco);
        Assert.True(persistido.Selecionado);
    }

    [Fact]
    public async Task SalvarAsync_InclusaoPosterior_DeveUsarMaiorIdMaisUm()
    {
        var clienteId = await SeedClienteAsync(NovoEndereco(id: 1), NovoEndereco(id: 5));

        var resultado = await _service.SalvarAsync(clienteId, NovoEndereco());

        Assert.True(resultado.Success);
        var enderecos = await ListarEnderecosPersistidosAsync(clienteId);
        Assert.Equal(new[] { 1, 5, 6 }, enderecos.Select(item => item.IdEndereco));
    }

    [Fact]
    public async Task SalvarAsync_InclusaoNaoSelecionada_DeveManterSelecaoAtual()
    {
        var clienteId = await SeedClienteAsync(NovoEndereco(id: 1, selecionado: true));

        var resultado = await _service.SalvarAsync(clienteId, NovoEndereco(selecionado: false));

        Assert.True(resultado.Success);
        var enderecos = await ListarEnderecosPersistidosAsync(clienteId);
        Assert.Equal(2, Assert.Single(enderecos, item => item.IdEndereco == 2).IdEndereco);
        Assert.True(enderecos.Single(item => item.IdEndereco == 1).Selecionado);
        Assert.False(enderecos.Single(item => item.IdEndereco == 2).Selecionado);
    }

    [Fact]
    public async Task SalvarAsync_InclusaoSelecionada_DeveDesmarcarDemais()
    {
        var clienteId = await SeedClienteAsync(NovoEndereco(id: 1, selecionado: true));

        var resultado = await _service.SalvarAsync(clienteId, NovoEndereco(selecionado: true));

        Assert.True(resultado.Success);
        var enderecos = await ListarEnderecosPersistidosAsync(clienteId);
        Assert.False(enderecos.Single(item => item.IdEndereco == 1).Selecionado);
        Assert.True(enderecos.Single(item => item.IdEndereco == 2).Selecionado);
    }

    [Fact]
    public async Task SalvarAsync_SelecaoDeEnderecoExistente_DeveDesmarcarDemais()
    {
        var clienteId = await SeedClienteAsync(
            NovoEndereco(id: 1, selecionado: true),
            NovoEndereco(id: 2));

        var resultado = await _service.SalvarAsync(clienteId, NovoEndereco(id: 2, selecionado: true));

        Assert.True(resultado.Success);
        Assert.Equal("Endereço alterado com sucesso.", resultado.Message);
        var enderecos = await ListarEnderecosPersistidosAsync(clienteId);
        Assert.False(enderecos.Single(item => item.IdEndereco == 1).Selecionado);
        Assert.True(enderecos.Single(item => item.IdEndereco == 2).Selecionado);
    }

    [Fact]
    public async Task SalvarAsync_Alteracao_DeveAtualizarENormalizarCampos()
    {
        var clienteId = await SeedClienteAsync(NovoEndereco(id: 1, cep: "12345678", estado: "pr"));
        var alteracao = NovoEndereco(
            id: 1,
            cep: "123.456-78",
            estado: " sp ",
            logradouro: "  Rua Nova  ");

        var resultado = await _service.SalvarAsync(clienteId, alteracao);

        Assert.True(resultado.Success);
        Assert.Equal("12345-678", alteracao.CEP);
        Assert.Equal("SP", alteracao.Estado);
        var persistido = Assert.Single(await ListarEnderecosPersistidosAsync(clienteId));
        Assert.Equal("12345-678", persistido.CEP);
        Assert.Equal("SP", persistido.Estado);
        Assert.Equal("  Rua Nova  ", persistido.Logradouro);
    }

    [Fact]
    public async Task SalvarAsync_EnderecoInexistenteNaAlteracao_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync(NovoEndereco(id: 1));

        var resultado = await _service.SalvarAsync(clienteId, NovoEndereco(id: int.MaxValue));

        Assert.False(resultado.Success);
        Assert.Equal("Endereço não encontrado.", resultado.Message);
        Assert.Empty(resultado.Errors);
        Assert.Single(await ListarEnderecosPersistidosAsync(clienteId));
    }

    [Fact]
    public async Task SalvarAsync_SemAlteracao_DeveRetornarMensagemEspecifica()
    {
        var clienteId = await SeedClienteAsync(NovoEndereco(id: 1, selecionado: true));
        var endereco = await _service.ObterAsync(clienteId, 1);

        var resultado = await _service.SalvarAsync(clienteId, endereco!);

        Assert.True(resultado.Success);
        Assert.Equal("Nenhum dado do endereço foi alterado.", resultado.Message);
        Assert.Single(await ListarEnderecosPersistidosAsync(clienteId));
    }

    [Fact]
    public async Task SalvarAsync_FalhaDePersistenciaNaInclusao_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync();
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaInsercaoEndereco BEFORE INSERT ON \"Endereco\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.SalvarAsync(clienteId, NovoEndereco());

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível salvar o endereço.", resultado.Message);
        Assert.Empty(await ListarEnderecosPersistidosAsync(clienteId));
    }

    [Fact]
    public async Task SalvarAsync_FalhaDePersistenciaNaAlteracao_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync(NovoEndereco(id: 1));
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaAlteracaoEndereco BEFORE UPDATE ON \"Endereco\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.SalvarAsync(clienteId, NovoEndereco(id: 1, logradouro: "Alterado"));

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível salvar o endereço.", resultado.Message);
        Assert.Equal("Rua das Flores", Assert.Single(await ListarEnderecosPersistidosAsync(clienteId)).Logradouro);
    }

    [Fact]
    public async Task ExcluirAsync_EnderecoNaoSelecionado_DeveExcluirSemAlterarSelecao()
    {
        var clienteId = await SeedClienteAsync(
            NovoEndereco(id: 1, selecionado: true),
            NovoEndereco(id: 2));

        var resultado = await _service.ExcluirAsync(clienteId, 2);

        Assert.True(resultado.Success);
        Assert.Equal("Endereço excluído com sucesso.", resultado.Message);
        var persistidos = await ListarEnderecosPersistidosAsync(clienteId);
        Assert.Equal(new[] { 1 }, persistidos.Select(item => item.IdEndereco));
        Assert.True(persistidos[0].Selecionado);
    }

    [Fact]
    public async Task ExcluirAsync_EnderecoSelecionado_DeveSelecionarMenorIdRestante()
    {
        var clienteId = await SeedClienteAsync(
            NovoEndereco(id: 1),
            NovoEndereco(id: 3, selecionado: true),
            NovoEndereco(id: 5));

        var resultado = await _service.ExcluirAsync(clienteId, 3);

        Assert.True(resultado.Success);
        var persistidos = await ListarEnderecosPersistidosAsync(clienteId);
        Assert.Equal(new[] { 1, 5 }, persistidos.Select(item => item.IdEndereco));
        Assert.True(persistidos.Single(item => item.IdEndereco == 1).Selecionado);
        Assert.False(persistidos.Single(item => item.IdEndereco == 5).Selecionado);
    }

    [Fact]
    public async Task ExcluirAsync_UltimoEndereco_DeveRemoverSemRealocacao()
    {
        var clienteId = await SeedClienteAsync(NovoEndereco(id: 1, selecionado: true));

        var resultado = await _service.ExcluirAsync(clienteId, 1);

        Assert.True(resultado.Success);
        Assert.Empty(await ListarEnderecosPersistidosAsync(clienteId));
    }

    [Fact]
    public async Task ExcluirAsync_EnderecoInexistente_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync(NovoEndereco(id: 1));

        var resultado = await _service.ExcluirAsync(clienteId, int.MaxValue);

        Assert.False(resultado.Success);
        Assert.Equal("Endereço não encontrado.", resultado.Message);
        Assert.Empty(resultado.Errors);
        Assert.Single(await ListarEnderecosPersistidosAsync(clienteId));
    }

    [Fact]
    public async Task ExcluirAsync_ClienteInexistente_DeveRetornarErro()
    {
        var resultado = await _service.ExcluirAsync(int.MaxValue, 1);

        Assert.False(resultado.Success);
        Assert.Equal("Cliente não encontrado.", resultado.Message);
        Assert.Empty(resultado.Errors);
    }

    [Fact]
    public async Task ExcluirAsync_FalhaDePersistencia_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync(NovoEndereco(id: 1));
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaExclusaoEndereco BEFORE DELETE ON \"Endereco\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.ExcluirAsync(clienteId, 1);

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível excluir o endereço.", resultado.Message);
        Assert.Single(await ListarEnderecosPersistidosAsync(clienteId));
    }
}
