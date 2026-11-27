using System.Linq.Expressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class PedidoServiceTests : IAsyncLifetime
{
    private SqliteTestDatabase _database = null!;
    private PedidoService _service = null!;

    public Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _service = new PedidoService(_database.Factory, new PedidoValidator(), new TestAppClock());
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _database.DisposeAsync().AsTask();

    private static DateTime Previsao() => new(2026, 12, 10, 14, 30, 0, DateTimeKind.Unspecified);

    private static ClienteModel NovoCliente(string nome = "Cliente") =>
        new()
        {
            Nome = nome,
            Email = "cliente@teste.com",
            Senha = "senha-teste",
            CPF = "12345678901234",
            DataNascimento = new DateTime(1990, 1, 1)
        };

    private static CriarPedidoItemRequest NovoItemCriacao(
        int produtoId,
        int quantidade = 1,
        double valorUnitario = 10) =>
        new()
        {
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

    private async Task<int> SeedClienteAsync(string nome = "Cliente")
    {
        var cliente = NovoCliente(nome);
        await _database.SeedAsync(cliente);
        return cliente.IdUsuario;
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

    private async Task<int> SeedPedidoAsync(
        int clienteId,
        DateTime? dataCriacao = null,
        DateTime? dataPedido = null,
        DateTime? dataPrevisaoEntrega = null,
        DateTime? dataEntrega = null,
        double valorTotal = 0,
        string? motivoReabertura = null)
    {
        var pedido = new PedidoModel
        {
            IdCliente = clienteId,
            DataCriacao = dataCriacao,
            DataPedido = dataPedido,
            DataPrevisaoEntrega = dataPrevisaoEntrega,
            DataEntrega = dataEntrega,
            ValorTotal = valorTotal,
            MotivoReabertura = motivoReabertura
        };
        await _database.SeedAsync(pedido);
        return pedido.IdPedido;
    }

    private async Task SeedItemAsync(
        int pedidoId,
        int produtoId,
        int quantidade = 1,
        double valorUnitario = 10) =>
        await _database.SeedAsync(NovoItemPersistido(pedidoId, produtoId, quantidade, valorUnitario));

    private static ItemPedidoModel NovoItemPersistido(
        int pedidoId,
        int produtoId,
        int quantidade,
        double valorUnitario) =>
        new()
        {
            IdPedido = pedidoId,
            IdProduto = produtoId,
            Quantidade = quantidade,
            ValorUnitario = valorUnitario
        };

    private async Task<PedidoModel> ObterPedidoPersistidoAsync(int id)
    {
        await using var context = _database.CreateContext();
        return await context.Pedidos.AsNoTracking().SingleAsync(pedido => pedido.IdPedido == id);
    }

    private const string IndicePedidoAberto = "IX_Pedido_IdCliente_DataPedido_EmAberto";
    private const string MensagemConflitoPedidoAberto = "Já existe um pedido em aberto para este cliente.";

    private static PostgresException ViolacaoPostgres(
        string sqlState = "23505",
        string constraintName = IndicePedidoAberto) =>
        new(
            "violação de unicidade simulada",
            "ERROR",
            "ERROR",
            sqlState,
            constraintName: constraintName);

    private static DbUpdateException NpgsqlEncapsulada() =>
        new("falha de persistência", new NpgsqlException("falha não relacionada"));

    private PedidoService CriarServicoComFalha(Exception excecao, bool falharNoSaveChanges)
    {
        var interceptador = new InterceptadorFalha(excecao, falharNoSaveChanges);
        var factory = new FabricaComInterceptador(_database.Options, interceptador);
        return new PedidoService(factory, new PedidoValidator(), new TestAppClock());
    }

    private async Task<(ServiceResult<PedidoModel> Resultado, int ClienteId)> TentarCriarComFalhaAsync(
        Exception excecao)
    {
        var clienteId = await SeedClienteAsync();
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);
        var servico = CriarServicoComFalha(excecao, falharNoSaveChanges: true);

        var resultado = await servico.CriarOuObterAbertoAsync(
            clienteId,
            Previsao(),
            new[] { NovoItemCriacao(produtoId) });

        return (resultado, clienteId);
    }

    private sealed class FabricaComInterceptador : IDbContextFactory<PaperFlowContext>
    {
        private readonly DbContextOptions<PaperFlowContext> _options;

        public FabricaComInterceptador(DbContextOptions<PaperFlowContext> options, IInterceptor interceptor)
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

    private sealed class InterceptadorFalha : ISaveChangesInterceptor, IQueryExpressionInterceptor
    {
        private readonly Exception _excecao;
        private readonly bool _falharNoSaveChanges;

        public InterceptadorFalha(Exception excecao, bool falharNoSaveChanges)
        {
            _excecao = excecao;
            _falharNoSaveChanges = falharNoSaveChanges;
        }

        public ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default) =>
            _falharNoSaveChanges
                ? ValueTask.FromException<InterceptionResult<int>>(_excecao)
                : ValueTask.FromResult(result);

        public Expression QueryCompilationStarting(
            Expression queryExpression,
            QueryExpressionEventData eventData)
        {
            if (!_falharNoSaveChanges)
            {
                throw _excecao;
            }

            return queryExpression;
        }

    }

    [Fact]
    public async Task ListarAsync_SemPedidos_DeveRetornarListaVazia()
    {
        var pedidos = await _service.ListarAsync();

        Assert.Empty(pedidos);
    }

    [Fact]
    public async Task ListarAsync_ComPedidos_DeveCarregarClienteEItens()
    {
        var clienteId = await SeedClienteAsync();
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);
        var pedidoId = await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 1, 1));
        await SeedItemAsync(pedidoId, produtoId);

        var pedidos = await _service.ListarAsync();

        var pedido = Assert.Single(pedidos);
        Assert.NotNull(pedido.Cliente);
        Assert.Equal(clienteId, pedido.Cliente.IdUsuario);
        Assert.Single(pedido.ItensPedido);
    }

    [Fact]
    public async Task ListarAsync_DeveOrdenarPorDataEIdDecrescentes()
    {
        var clienteAntigoId = await SeedClienteAsync("Antigo");
        var clienteRecenteId = await SeedClienteAsync("Recente");
        var clienteEmpateId = await SeedClienteAsync("Empate");
        var dataAntiga = new DateTime(2026, 1, 1);
        var dataRecente = new DateTime(2026, 3, 1);
        var pedidoAntigo = await SeedPedidoAsync(clienteAntigoId, dataCriacao: dataAntiga);
        var pedidoRecente = await SeedPedidoAsync(clienteRecenteId, dataCriacao: dataRecente);
        var pedidoFechado = await SeedPedidoAsync(
            clienteAntigoId,
            dataPedido: new DateTime(2026, 2, 1));
        var pedidoRecenteEmpate = await SeedPedidoAsync(clienteEmpateId, dataCriacao: dataRecente);

        var pedidos = await _service.ListarAsync();

        Assert.Equal(
            new[] { pedidoRecenteEmpate, pedidoRecente, pedidoFechado, pedidoAntigo },
            pedidos.Select(pedido => pedido.IdPedido));
    }

    [Fact]
    public async Task ListarPorClienteAsync_DeveFiltrarPorCliente()
    {
        var clienteUm = await SeedClienteAsync("Um");
        var clienteDois = await SeedClienteAsync("Dois");
        var pedidoUm = await SeedPedidoAsync(clienteUm, dataCriacao: new DateTime(2026, 1, 1));
        await SeedPedidoAsync(clienteDois, dataCriacao: new DateTime(2026, 1, 1));

        var pedidos = await _service.ListarPorClienteAsync(clienteUm);

        Assert.Equal(new[] { pedidoUm }, pedidos.Select(pedido => pedido.IdPedido));
    }

    [Fact]
    public async Task ListarPorClienteAsync_ClienteInexistente_DeveRetornarListaVazia()
    {
        var pedidos = await _service.ListarPorClienteAsync(int.MaxValue);

        Assert.Empty(pedidos);
    }

    [Fact]
    public async Task ListarPorClienteAsync_DeveAplicarMesmaOrdenacao()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoAntigo = await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 1, 1));
        var pedidoRecente = await SeedPedidoAsync(
            clienteId,
            dataPedido: new DateTime(2026, 3, 1));

        var pedidos = await _service.ListarPorClienteAsync(clienteId);

        Assert.Equal(new[] { pedidoRecente, pedidoAntigo }, pedidos.Select(pedido => pedido.IdPedido));
    }

    [Fact]
    public async Task ObterAsync_IdExistente_DeveCarregarClienteItensEProdutos()
    {
        var clienteId = await SeedClienteAsync();
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);
        var pedidoId = await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 1, 1));
        await SeedItemAsync(pedidoId, produtoId);

        var pedido = await _service.ObterAsync(pedidoId);

        Assert.NotNull(pedido);
        Assert.Equal(pedidoId, pedido.IdPedido);
        Assert.NotNull(pedido.Cliente);
        var item = Assert.Single(pedido.ItensPedido);
        Assert.NotNull(item.Produto);
        Assert.Equal(produtoId, item.Produto.IdProduto);
        Assert.Equal("Produto", item.Produto.Nome);
    }

    [Fact]
    public async Task ObterAsync_IdInexistente_DeveRetornarNull()
    {
        var pedido = await _service.ObterAsync(int.MaxValue);

        Assert.Null(pedido);
    }

    [Fact]
    public async Task CriarOuObterAbertoAsync_SobrecargaSemItens_DeveRetornarErroDeValidacao()
    {
        var clienteId = await SeedClienteAsync();

        var resultado = await _service.CriarOuObterAbertoAsync(clienteId, Previsao());

        Assert.False(resultado.Success);
        Assert.Equal("Revise os campos destacados.", resultado.Message);
        Assert.Equal(
            new[] { "Adicione pelo menos um item ao pedido." },
            resultado.Errors["ItensPedido"]);
        Assert.Empty(await _service.ListarPorClienteAsync(clienteId));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task CriarOuObterAbertoAsync_ClienteInvalido_DeveRetornarErro(int clienteId)
    {
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);

        var resultado = await _service.CriarOuObterAbertoAsync(
            clienteId,
            Previsao(),
            new[] { NovoItemCriacao(produtoId) });

        Assert.False(resultado.Success);
        Assert.Equal(new[] { "Selecione o cliente para criar o pedido." }, resultado.Errors["ClienteId"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CriarOuObterAbertoAsync_PrevisaoInvalida_DeveRetornarErro(bool usarDefault)
    {
        var clienteId = await SeedClienteAsync();
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);
        DateTime? previsao = usarDefault ? default(DateTime) : null;

        var resultado = await _service.CriarOuObterAbertoAsync(
            clienteId,
            previsao,
            new[] { NovoItemCriacao(produtoId) });

        Assert.False(resultado.Success);
        Assert.Equal(
            new[] { "Informe uma data de previsão de entrega válida." },
            resultado.Errors["DataPrevisaoEntrega"]);
    }

    [Fact]
    public async Task CriarOuObterAbertoAsync_SemItens_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync();

        var resultado = await _service.CriarOuObterAbertoAsync(
            clienteId,
            Previsao(),
            Array.Empty<CriarPedidoItemRequest>());

        Assert.False(resultado.Success);
        Assert.Equal(new[] { "Adicione pelo menos um item ao pedido." }, resultado.Errors["ItensPedido"]);
    }

    [Fact]
    public async Task CriarOuObterAbertoAsync_ProdutosDuplicados_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync();
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);

        var resultado = await _service.CriarOuObterAbertoAsync(
            clienteId,
            Previsao(),
            new[] { NovoItemCriacao(produtoId), NovoItemCriacao(produtoId) });

        Assert.False(resultado.Success);
        Assert.Equal(
            new[] { "Não é possível adicionar o mesmo produto mais de uma vez ao pedido." },
            resultado.Errors["ItensPedido"]);
    }

    [Theory]
    [InlineData(0, 1, 10d, "ItensPedido[0].IdProduto", "Selecione um produto.")]
    [InlineData(1, 0, 10d, "ItensPedido[0].Quantidade", "A quantidade deve ser maior que zero.")]
    [InlineData(1, 1, 0d, "ItensPedido[0].ValorUnitario", "O valor unitário deve ser maior que zero.")]
    public async Task CriarOuObterAbertoAsync_ItemInvalido_DeveRetornarErro(
        int produtoId,
        int quantidade,
        double valorUnitario,
        string campo,
        string mensagem)
    {
        var clienteId = await SeedClienteAsync();

        var resultado = await _service.CriarOuObterAbertoAsync(
            clienteId,
            Previsao(),
            new[] { NovoItemCriacao(produtoId, quantidade, valorUnitario) });

        Assert.False(resultado.Success);
        Assert.Equal(new[] { mensagem }, resultado.Errors[campo]);
    }

    [Fact]
    public async Task CriarOuObterAbertoAsync_ClienteInexistente_DeveRetornarErro()
    {
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);

        var resultado = await _service.CriarOuObterAbertoAsync(
            int.MaxValue,
            Previsao(),
            new[] { NovoItemCriacao(produtoId) });

        Assert.False(resultado.Success);
        Assert.Equal("Cliente não encontrado.", resultado.Message);
    }

    [Fact]
    public async Task CriarOuObterAbertoAsync_ProdutoInexistente_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync();

        var resultado = await _service.CriarOuObterAbertoAsync(
            clienteId,
            Previsao(),
            new[] { NovoItemCriacao(int.MaxValue) });

        Assert.False(resultado.Success);
        Assert.Equal("Revise os campos destacados.", resultado.Message);
        Assert.Equal(
            new[] { "Produto informado em um dos itens não foi encontrado." },
            resultado.Errors["ItensPedido"]);
        Assert.Empty(await _service.ListarPorClienteAsync(clienteId));
    }

    [Fact]
    public async Task CriarOuObterAbertoAsync_CriacaoValida_DeveCriarPedidoComItensEValorTotal()
    {
        var clienteId = await SeedClienteAsync();
        var idCategoria = await SeedCategoriaAsync();
        var produtoUm = await SeedProdutoAsync("Um", idCategoria);
        var produtoDois = await SeedProdutoAsync("Dois", idCategoria);

        var resultado = await _service.CriarOuObterAbertoAsync(
            clienteId,
            Previsao(),
            new[]
            {
                NovoItemCriacao(produtoUm, quantidade: 2, valorUnitario: 10),
                NovoItemCriacao(produtoDois, quantidade: 3, valorUnitario: 5)
            });

        Assert.True(resultado.Success);
        Assert.Equal("Pedido aberto criado com sucesso", resultado.Message);
        Assert.NotNull(resultado.Value);
        Assert.Equal(clienteId, resultado.Value.IdCliente);
        Assert.Null(resultado.Value.DataPedido);
        Assert.Equal(Previsao(), resultado.Value.DataPrevisaoEntrega);
        Assert.Equal(35, resultado.Value.ValorTotal);

        var persistido = await ObterPedidoPersistidoAsync(resultado.Value.IdPedido);
        Assert.Equal(35, persistido.ValorTotal);
        Assert.NotNull(persistido.DataCriacao);
        await using var context = _database.CreateContext();
        var itens = await context.ItensPedidos
            .AsNoTracking()
            .Where(item => item.IdPedido == resultado.Value.IdPedido)
            .ToListAsync();
        Assert.Equal(2, itens.Count);
    }

    [Fact]
    public async Task CriarOuObterAbertoAsync_PedidoAbertoExistente_DeveReaproveitarERecalcular()
    {
        var clienteId = await SeedClienteAsync();
        var idCategoria = await SeedCategoriaAsync();
        var produtoUm = await SeedProdutoAsync("Um", idCategoria);
        var produtoDois = await SeedProdutoAsync("Dois", idCategoria);
        var pedidoId = await SeedPedidoAsync(
            clienteId,
            dataCriacao: new DateTime(2026, 1, 1),
            valorTotal: 999);
        await SeedItemAsync(pedidoId, produtoUm, quantidade: 1, valorUnitario: 10);

        var resultado = await _service.CriarOuObterAbertoAsync(
            clienteId,
            Previsao(),
            new[]
            {
                NovoItemCriacao(produtoUm, quantidade: 2, valorUnitario: 10),
                NovoItemCriacao(produtoDois, quantidade: 1, valorUnitario: 5)
            });

        Assert.True(resultado.Success);
        Assert.Equal("Itens adicionados ao pedido em aberto com sucesso.", resultado.Message);
        Assert.Equal(pedidoId, resultado.Value.IdPedido);
        Assert.Single(await _service.ListarPorClienteAsync(clienteId));
        Assert.Equal(25, (await ObterPedidoPersistidoAsync(pedidoId)).ValorTotal);
        await using var context = _database.CreateContext();
        var itens = await context.ItensPedidos
            .AsNoTracking()
            .Where(item => item.IdPedido == pedidoId)
            .ToListAsync();
        Assert.Equal(2, itens.Count);
        Assert.Equal(2, itens.Single(item => item.IdProduto == produtoUm).Quantidade);
    }

    [Fact]
    public async Task CriarOuObterAbertoAsync_SomentePedidoFechado_DeveCriarNovoPedido()
    {
        var clienteId = await SeedClienteAsync();
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);
        var pedidoFechado = await SeedPedidoAsync(
            clienteId,
            dataPedido: new DateTime(2026, 1, 2));

        var resultado = await _service.CriarOuObterAbertoAsync(
            clienteId,
            Previsao(),
            new[] { NovoItemCriacao(produtoId) });

        Assert.True(resultado.Success);
        Assert.NotEqual(pedidoFechado, resultado.Value.IdPedido);
        Assert.Null(resultado.Value.DataPedido);
        Assert.Equal(2, (await _service.ListarPorClienteAsync(clienteId)).Count);
    }

    [Fact]
    public async Task CriarOuObterAbertoAsync_FalhaNaInsercaoDosItens_DeveReverterPedido()
    {
        var clienteId = await SeedClienteAsync();
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaInsercaoItemPedido BEFORE INSERT ON \"ItemPedido\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.CriarOuObterAbertoAsync(
            clienteId,
            Previsao(),
            new[] { NovoItemCriacao(produtoId) });

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível criar o pedido.", resultado.Message);
        Assert.Empty(await _service.ListarPorClienteAsync(clienteId));
    }

    [Fact]
    public async Task CriarOuObterAbertoAsync_FalhaNoSegundoSaveChanges_DeveReverterItens()
    {
        var clienteId = await SeedClienteAsync();
        var idCategoria = await SeedCategoriaAsync();
        var produtoUm = await SeedProdutoAsync("Um", idCategoria);
        var produtoDois = await SeedProdutoAsync("Dois", idCategoria);
        var pedidoId = await SeedPedidoAsync(
            clienteId,
            dataCriacao: new DateTime(2026, 1, 1),
            valorTotal: 999);
        await SeedItemAsync(pedidoId, produtoUm, quantidade: 1, valorUnitario: 10);
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaAtualizacaoPedidoCriar BEFORE UPDATE ON \"Pedido\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.CriarOuObterAbertoAsync(
            clienteId,
            Previsao(),
            new[] { NovoItemCriacao(produtoDois, quantidade: 2, valorUnitario: 5) });

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível atualizar o pedido em aberto.", resultado.Message);
        Assert.Equal(999, (await ObterPedidoPersistidoAsync(pedidoId)).ValorTotal);
        await using var context = _database.CreateContext();
        var itens = await context.ItensPedidos
            .AsNoTracking()
            .Where(item => item.IdPedido == pedidoId)
            .ToListAsync();
        Assert.Single(itens);
        Assert.Equal(produtoUm, itens[0].IdProduto);
    }

    [Fact]
    public async Task AtualizarPrevisaoEntregaAsync_PedidoAberto_DeveAtualizar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 1, 1));

        var resultado = await _service.AtualizarPrevisaoEntregaAsync(pedidoId, Previsao());

        Assert.True(resultado.Success);
        Assert.Equal("Previsão de entrega atualizada com sucesso.", resultado.Message);
        Assert.Equal(Previsao(), (await ObterPedidoPersistidoAsync(pedidoId)).DataPrevisaoEntrega);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AtualizarPrevisaoEntregaAsync_DataInvalida_DeveRetornarErro(bool usarDefault)
    {
        DateTime? previsao = usarDefault ? default(DateTime) : null;

        var resultado = await _service.AtualizarPrevisaoEntregaAsync(1, previsao);

        Assert.False(resultado.Success);
        Assert.Equal(
            new[] { "Informe uma data de previsão de entrega válida." },
            resultado.Errors["DataPrevisaoEntrega"]);
    }

    [Fact]
    public async Task AtualizarPrevisaoEntregaAsync_PedidoInexistente_DeveRetornarErro()
    {
        var resultado = await _service.AtualizarPrevisaoEntregaAsync(int.MaxValue, Previsao());

        Assert.False(resultado.Success);
        Assert.Equal("Pedido não encontrado.", resultado.Message);
    }

    [Fact]
    public async Task AtualizarPrevisaoEntregaAsync_PedidoFechado_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, dataPedido: new DateTime(2026, 1, 2));

        var resultado = await _service.AtualizarPrevisaoEntregaAsync(pedidoId, Previsao());

        Assert.False(resultado.Success);
        Assert.Equal(
            "A data de previsão de entrega só pode ser alterada em pedidos em aberto.",
            resultado.Message);
    }

    [Fact]
    public async Task AtualizarPrevisaoEntregaAsync_FalhaDePersistencia_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 1, 1));
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaPrevisaoEntrega BEFORE UPDATE ON \"Pedido\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.AtualizarPrevisaoEntregaAsync(pedidoId, Previsao());

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível atualizar a previsão de entrega.", resultado.Message);
    }

    [Fact]
    public async Task ExcluirAsync_PedidoAberto_DeveExcluir()
    {
        var clienteId = await SeedClienteAsync();
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);
        var pedidoId = await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 1, 1));
        await SeedItemAsync(pedidoId, produtoId);

        var resultado = await _service.ExcluirAsync(pedidoId);

        Assert.True(resultado.Success);
        Assert.Equal("Pedido excluído com sucesso.", resultado.Message);
        Assert.Empty(await _service.ListarPorClienteAsync(clienteId));
    }

    [Fact]
    public async Task ExcluirAsync_PedidoFechado_DeveBloquear()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, dataPedido: new DateTime(2026, 1, 2));

        var resultado = await _service.ExcluirAsync(pedidoId);

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível excluir o pedido.", resultado.Message);
        Assert.Equal(
            new[] { "Somente pedidos em aberto podem ser excluídos." },
            resultado.Errors["DataPedido"]);
        Assert.Single(await _service.ListarPorClienteAsync(clienteId));
    }

    [Fact]
    public async Task ExcluirAsync_PedidoInexistente_DeveRetornarErro()
    {
        var resultado = await _service.ExcluirAsync(int.MaxValue);

        Assert.False(resultado.Success);
        Assert.Equal("Pedido não encontrado.", resultado.Message);
        Assert.Empty(resultado.Errors);
    }

    [Fact]
    public async Task ExcluirAsync_FalhaDePersistencia_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 1, 1));
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaExclusaoPedido BEFORE DELETE ON \"Pedido\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.ExcluirAsync(pedidoId);

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível excluir o pedido.", resultado.Message);
        Assert.Single(await _service.ListarPorClienteAsync(clienteId));
    }

    [Fact]
    public async Task FecharAsync_Valido_DeveRegistrarDataPedido()
    {
        var clienteId = await SeedClienteAsync();
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);
        var pedidoId = await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 1, 1));
        await SeedItemAsync(pedidoId, produtoId);

        var resultado = await _service.FecharAsync(pedidoId);

        Assert.True(resultado.Success);
        Assert.Equal("Pedido fechado com sucesso.", resultado.Message);
        Assert.NotNull((await ObterPedidoPersistidoAsync(pedidoId)).DataPedido);
    }

    [Fact]
    public async Task FecharAsync_PedidoInexistente_DeveRetornarErro()
    {
        var resultado = await _service.FecharAsync(int.MaxValue);

        Assert.False(resultado.Success);
        Assert.Equal("Pedido não encontrado.", resultado.Message);
    }

    [Fact]
    public async Task FecharAsync_SemItens_DeveRetornarErroComDetalhes()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 1, 1));

        var resultado = await _service.FecharAsync(pedidoId);

        Assert.False(resultado.Success);
        Assert.Equal(
            "Não foi possível fechar o pedido. Não é possível fechar um pedido sem itens.",
            resultado.Message);
        Assert.Equal(
            new[] { "Não é possível fechar um pedido sem itens." },
            resultado.Errors["ItensPedido"]);
        Assert.Null((await ObterPedidoPersistidoAsync(pedidoId)).DataPedido);
    }

    [Fact]
    public async Task FecharAsync_JaFechado_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, dataPedido: new DateTime(2026, 1, 2));

        var resultado = await _service.FecharAsync(pedidoId);

        Assert.False(resultado.Success);
        Assert.Equal("Este pedido já foi fechado.", resultado.Message);
    }

    [Fact]
    public async Task FecharAsync_FalhaDePersistencia_DeveReverterDataPedido()
    {
        var clienteId = await SeedClienteAsync();
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);
        var pedidoId = await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 1, 1));
        await SeedItemAsync(pedidoId, produtoId);
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaFechamentoPedido BEFORE UPDATE ON \"Pedido\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.FecharAsync(pedidoId);

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível fechar o pedido.", resultado.Message);
        Assert.Null((await ObterPedidoPersistidoAsync(pedidoId)).DataPedido);
    }

    [Fact]
    public async Task EntregarAsync_Valido_DevePersistirDataSemHora()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, dataPedido: new DateTime(2026, 1, 2));
        var dataEntrega = new DateTime(2026, 12, 10, 15, 45, 30, DateTimeKind.Unspecified);

        var resultado = await _service.EntregarAsync(pedidoId, dataEntrega);

        Assert.True(resultado.Success);
        Assert.Equal("Entrega registrada com sucesso.", resultado.Message);
        var persistido = await ObterPedidoPersistidoAsync(pedidoId);
        Assert.Equal(new DateTime(2026, 12, 10), persistido.DataEntrega);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntregarAsync_DataInvalida_DeveRetornarErro(bool usarDefault)
    {
        DateTime? dataEntrega = usarDefault ? default(DateTime) : null;

        var resultado = await _service.EntregarAsync(1, dataEntrega);

        Assert.False(resultado.Success);
        Assert.Equal(new[] { "Informe uma data de entrega válida." }, resultado.Errors["DataEntrega"]);
    }

    [Fact]
    public async Task EntregarAsync_PedidoInexistente_DeveRetornarErro()
    {
        var resultado = await _service.EntregarAsync(int.MaxValue, new DateTime(2026, 12, 10));

        Assert.False(resultado.Success);
        Assert.Equal("Pedido não encontrado.", resultado.Message);
    }

    [Fact]
    public async Task EntregarAsync_PedidoAberto_DeveExigirFechamento()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 1, 1));

        var resultado = await _service.EntregarAsync(pedidoId, new DateTime(2026, 12, 10));

        Assert.False(resultado.Success);
        Assert.Equal("Feche o pedido antes de registrar a entrega.", resultado.Message);
        Assert.Null((await ObterPedidoPersistidoAsync(pedidoId)).DataEntrega);
    }

    [Fact]
    public async Task EntregarAsync_PedidoJaEntregue_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(
            clienteId,
            dataPedido: new DateTime(2026, 1, 2),
            dataEntrega: new DateTime(2026, 1, 5));

        var resultado = await _service.EntregarAsync(pedidoId, new DateTime(2026, 12, 10));

        Assert.False(resultado.Success);
        Assert.Equal("Este pedido já foi entregue.", resultado.Message);
    }

    [Fact]
    public async Task EntregarAsync_FalhaDePersistencia_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, dataPedido: new DateTime(2026, 1, 2));
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaEntregaPedido BEFORE UPDATE ON \"Pedido\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.EntregarAsync(pedidoId, new DateTime(2026, 12, 10));

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível registrar a entrega.", resultado.Message);
        Assert.DoesNotContain("falha simulada", resultado.Message);
        Assert.Null((await ObterPedidoPersistidoAsync(pedidoId)).DataEntrega);
    }

    [Fact]
    public async Task EntregarAsync_ExcecaoNaoRelacionada_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, dataPedido: new DateTime(2026, 1, 2));
        var servico = CriarServicoComFalha(
            new InvalidOperationException("falha não relacionada"),
            falharNoSaveChanges: false);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => servico.EntregarAsync(pedidoId, new DateTime(2026, 12, 10)));

        Assert.Null((await ObterPedidoPersistidoAsync(pedidoId)).DataEntrega);
    }

    [Fact]
    public async Task EntregarAsync_OutraExcecaoNpgsql_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, dataPedido: new DateTime(2026, 1, 2));
        var servico = CriarServicoComFalha(
            new NpgsqlException("falha não relacionada"),
            falharNoSaveChanges: false);

        await Assert.ThrowsAsync<NpgsqlException>(
            () => servico.EntregarAsync(pedidoId, new DateTime(2026, 12, 10)));

        Assert.Null((await ObterPedidoPersistidoAsync(pedidoId)).DataEntrega);
    }

    [Fact]
    public async Task AtualizarPrevisaoEntregaAsync_OutraExcecaoNpgsql_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);
        var servico = CriarServicoComFalha(new NpgsqlException("falha não relacionada"), falharNoSaveChanges: false);

        await Assert.ThrowsAsync<NpgsqlException>(
            () => servico.AtualizarPrevisaoEntregaAsync(pedidoId, Previsao()));
    }

    [Fact]
    public async Task AtualizarPrevisaoEntregaAsync_NpgsqlEncapsuladaEmDbUpdateException_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);
        var servico = CriarServicoComFalha(NpgsqlEncapsulada(), falharNoSaveChanges: false);

        await Assert.ThrowsAsync<DbUpdateException>(
            () => servico.AtualizarPrevisaoEntregaAsync(pedidoId, Previsao()));
    }

    [Fact]
    public async Task ExcluirAsync_OutraExcecaoNpgsql_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);
        var servico = CriarServicoComFalha(new NpgsqlException("falha não relacionada"), falharNoSaveChanges: false);

        await Assert.ThrowsAsync<NpgsqlException>(() => servico.ExcluirAsync(pedidoId));
    }

    [Fact]
    public async Task ExcluirAsync_NpgsqlEncapsuladaEmDbUpdateException_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);
        var servico = CriarServicoComFalha(NpgsqlEncapsulada(), falharNoSaveChanges: false);

        await Assert.ThrowsAsync<DbUpdateException>(() => servico.ExcluirAsync(pedidoId));
    }

    [Fact]
    public async Task FecharAsync_OutraExcecaoNpgsql_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);
        var produtoId = await SeedProdutoAsync("Produto", await SeedCategoriaAsync());
        await SeedItemAsync(pedidoId, produtoId);
        var servico = CriarServicoComFalha(new NpgsqlException("falha não relacionada"), falharNoSaveChanges: false);

        await Assert.ThrowsAsync<NpgsqlException>(() => servico.FecharAsync(pedidoId));
    }

    [Fact]
    public async Task FecharAsync_NpgsqlEncapsuladaEmDbUpdateException_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);
        var produtoId = await SeedProdutoAsync("Produto", await SeedCategoriaAsync());
        await SeedItemAsync(pedidoId, produtoId);
        var servico = CriarServicoComFalha(NpgsqlEncapsulada(), falharNoSaveChanges: false);

        await Assert.ThrowsAsync<DbUpdateException>(() => servico.FecharAsync(pedidoId));
    }

    [Fact]
    public async Task AtualizarPrevisaoEntregaAsync_OperationCanceledException_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);
        var servico = CriarServicoComFalha(
            new OperationCanceledException("cancelamento solicitado"),
            falharNoSaveChanges: false);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => servico.AtualizarPrevisaoEntregaAsync(pedidoId, Previsao()));
    }

    [Fact]
    public async Task FecharAsync_TaskCanceledException_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId);
        var produtoId = await SeedProdutoAsync("Produto", await SeedCategoriaAsync());
        await SeedItemAsync(pedidoId, produtoId);
        var servico = CriarServicoComFalha(new TaskCanceledException(), falharNoSaveChanges: false);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => servico.FecharAsync(pedidoId));
    }

    [Fact]
    public async Task ReabrirAsync_Valido_DeveLimparDatasERegistrarMotivo()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(
            clienteId,
            dataPedido: new DateTime(2026, 1, 2),
            dataEntrega: new DateTime(2026, 1, 5));

        var resultado = await _service.ReabrirAsync(pedidoId, "  Correção de dados  ");

        Assert.True(resultado.Success);
        Assert.Equal("Pedido reaberto com sucesso.", resultado.Message);
        var persistido = await ObterPedidoPersistidoAsync(pedidoId);
        Assert.Null(persistido.DataEntrega);
        Assert.Null(persistido.DataPedido);
        Assert.NotNull(persistido.DataReabertura);
        Assert.Equal("Correção de dados", persistido.MotivoReabertura);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ReabrirAsync_MotivoAusente_DeveRetornarErro(string? motivo)
    {
        var resultado = await _service.ReabrirAsync(1, motivo!);

        Assert.False(resultado.Success);
        Assert.Equal(new[] { "Informe o motivo da reabertura." }, resultado.Errors["Motivo"]);
    }

    [Fact]
    public async Task ReabrirAsync_PedidoInexistente_DeveRetornarErro()
    {
        var resultado = await _service.ReabrirAsync(int.MaxValue, "Motivo");

        Assert.False(resultado.Success);
        Assert.Equal("Pedido não encontrado.", resultado.Message);
    }

    [Fact]
    public async Task ReabrirAsync_PedidoNaoEntregue_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, dataPedido: new DateTime(2026, 1, 2));

        var resultado = await _service.ReabrirAsync(pedidoId, "Motivo");

        Assert.False(resultado.Success);
        Assert.Equal("Somente pedidos entregues podem ser reabertos.", resultado.Message);
    }

    [Fact]
    public async Task ReabrirAsync_FalhaDePersistencia_DeveRetornarErro()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(
            clienteId,
            dataPedido: new DateTime(2026, 1, 2),
            dataEntrega: new DateTime(2026, 1, 5));
        await _database.ExecuteSqlAsync(
            "CREATE TRIGGER FalhaReaberturaPedido BEFORE UPDATE ON \"Pedido\" " +
            "BEGIN SELECT RAISE(ABORT, 'falha simulada'); END;");

        var resultado = await _service.ReabrirAsync(pedidoId, "Motivo");

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível reabrir o pedido.", resultado.Message);
        Assert.DoesNotContain("falha simulada", resultado.Message);
        var persistido = await ObterPedidoPersistidoAsync(pedidoId);
        Assert.NotNull(persistido.DataEntrega);
        Assert.Null(persistido.DataReabertura);
    }

    [Fact]
    public async Task ReabrirAsync_ExcecaoNaoRelacionada_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(
            clienteId,
            dataPedido: new DateTime(2026, 1, 2),
            dataEntrega: new DateTime(2026, 1, 5));
        var servico = CriarServicoComFalha(
            new InvalidOperationException("falha não relacionada"),
            falharNoSaveChanges: false);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => servico.ReabrirAsync(pedidoId, "Motivo"));

        var persistido = await ObterPedidoPersistidoAsync(pedidoId);
        Assert.NotNull(persistido.DataEntrega);
        Assert.Null(persistido.DataReabertura);
    }

    [Fact]
    public async Task ReabrirAsync_OutraExcecaoNpgsql_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoId = await SeedPedidoAsync(
            clienteId,
            dataPedido: new DateTime(2026, 1, 2),
            dataEntrega: new DateTime(2026, 1, 5));
        var servico = CriarServicoComFalha(
            new NpgsqlException("falha não relacionada"),
            falharNoSaveChanges: false);

        await Assert.ThrowsAsync<NpgsqlException>(
            () => servico.ReabrirAsync(pedidoId, "Motivo"));

        var persistido = await ObterPedidoPersistidoAsync(pedidoId);
        Assert.NotNull(persistido.DataEntrega);
        Assert.Null(persistido.DataReabertura);
    }

    [Fact]
    public async Task IndiceParcial_DeveExistirNoBancoSQLiteComFiltroDePedidoAberto()
    {
        await using var context = _database.CreateContext();
        var definicoes = await context.Database
            .SqlQueryRaw<string>(
                $"SELECT sql FROM sqlite_master WHERE type = 'index' AND name = '{IndicePedidoAberto}'")
            .ToListAsync();

        var definicao = Assert.Single(definicoes);
        Assert.Contains("UNIQUE", definicao, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"IdCliente\"", definicao, StringComparison.Ordinal);
        Assert.Contains("\"DataPedido\" IS NULL", definicao, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IndiceParcial_DevePermitirUmPedidoAbertoPorCliente()
    {
        var clienteId = await SeedClienteAsync();

        var pedidoId = await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 1, 1));

        var persistido = await ObterPedidoPersistidoAsync(pedidoId);
        Assert.Equal(clienteId, persistido.IdCliente);
        Assert.Null(persistido.DataPedido);
    }

    [Fact]
    public async Task IndiceParcial_DeveRejeitarSegundoPedidoAbertoDoMesmoCliente()
    {
        var clienteId = await SeedClienteAsync();
        await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 1, 1));

        var excecao = await Assert.ThrowsAsync<DbUpdateException>(
            () => SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 2, 1)));

        Assert.IsAssignableFrom<SqliteException>(excecao.InnerException);
        Assert.Single(await _service.ListarPorClienteAsync(clienteId));
    }

    [Fact]
    public async Task IndiceParcial_DevePermitirPedidosAbertosDeClientesDiferentes()
    {
        var clienteUm = await SeedClienteAsync("Um");
        var clienteDois = await SeedClienteAsync("Dois");

        var pedidoUm = await SeedPedidoAsync(clienteUm, dataCriacao: new DateTime(2026, 1, 1));
        var pedidoDois = await SeedPedidoAsync(clienteDois, dataCriacao: new DateTime(2026, 1, 1));

        Assert.Null((await ObterPedidoPersistidoAsync(pedidoUm)).DataPedido);
        Assert.Null((await ObterPedidoPersistidoAsync(pedidoDois)).DataPedido);
    }

    [Fact]
    public async Task IndiceParcial_DevePermitirNovoPedidoAbertoAposFechamentoDoAnterior()
    {
        var clienteId = await SeedClienteAsync();
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);
        var pedidoId = await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 1, 1));
        await SeedItemAsync(pedidoId, produtoId);

        var fechamento = await _service.FecharAsync(pedidoId);
        Assert.True(fechamento.Success);

        var novoPedidoId = await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 2, 1));

        Assert.NotNull((await ObterPedidoPersistidoAsync(pedidoId)).DataPedido);
        Assert.Null((await ObterPedidoPersistidoAsync(novoPedidoId)).DataPedido);
        Assert.Equal(2, (await _service.ListarPorClienteAsync(clienteId)).Count);
    }

    [Fact]
    public async Task IndiceParcial_NaoDeveRestringirPedidosFechadosOuEntregues()
    {
        var clienteId = await SeedClienteAsync();
        var dataReferencia = new DateTime(2026, 1, 1);

        var fechadoUm = await SeedPedidoAsync(clienteId, dataPedido: dataReferencia);
        var fechadoDois = await SeedPedidoAsync(clienteId, dataPedido: dataReferencia.AddDays(1));
        var entregue = await SeedPedidoAsync(
            clienteId,
            dataPedido: dataReferencia.AddDays(2),
            dataEntrega: dataReferencia.AddDays(3));

        Assert.Equal(3, (await _service.ListarPorClienteAsync(clienteId)).Count);
        Assert.NotNull((await ObterPedidoPersistidoAsync(fechadoUm)).DataPedido);
        Assert.NotNull((await ObterPedidoPersistidoAsync(fechadoDois)).DataPedido);
        Assert.NotNull((await ObterPedidoPersistidoAsync(entregue)).DataEntrega);
    }

    [Fact]
    public async Task CriarOuObterAbertoAsync_ViolacaoDoIndice_DeveRetornarMensagemDeNegocio()
    {
        var (resultado, clienteId) = await TentarCriarComFalhaAsync(
            new DbUpdateException("falha de persistência", ViolacaoPostgres()));

        Assert.False(resultado.Success);
        Assert.Equal(MensagemConflitoPedidoAberto, resultado.Message);
        Assert.Empty(await _service.ListarPorClienteAsync(clienteId));
    }

    [Fact]
    public async Task CriarOuObterAbertoAsync_SqlStateDiferente_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var produtoId = await SeedProdutoAsync("Produto", await SeedCategoriaAsync());
        var servico = CriarServicoComFalha(
            new DbUpdateException(
                "falha de persistência",
                ViolacaoPostgres(sqlState: "23503")),
            falharNoSaveChanges: true);

        await Assert.ThrowsAsync<DbUpdateException>(() => servico.CriarOuObterAbertoAsync(
            clienteId,
            Previsao(),
            new[] { NovoItemCriacao(produtoId) }));

        Assert.Empty(await _service.ListarPorClienteAsync(clienteId));
    }

    [Fact]
    public async Task CriarOuObterAbertoAsync_OutraConstraintUnica_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var produtoId = await SeedProdutoAsync("Produto", await SeedCategoriaAsync());
        var servico = CriarServicoComFalha(
            new DbUpdateException(
                "falha de persistência",
                ViolacaoPostgres(constraintName: "IX_Outro_Indice")),
            falharNoSaveChanges: true);

        await Assert.ThrowsAsync<DbUpdateException>(() => servico.CriarOuObterAbertoAsync(
            clienteId,
            Previsao(),
            new[] { NovoItemCriacao(produtoId) }));

        Assert.Empty(await _service.ListarPorClienteAsync(clienteId));
    }

    [Fact]
    public async Task CriarOuObterAbertoAsync_SemPostgresException_DeveRetornarErroGenerico()
    {
        var (resultado, clienteId) = await TentarCriarComFalhaAsync(
            new DbUpdateException("falha de persistência", new InvalidOperationException("falha interna")));

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível criar o pedido.", resultado.Message);
        Assert.Empty(await _service.ListarPorClienteAsync(clienteId));
    }

    [Fact]
    public async Task CriarOuObterAbertoAsync_ViolacaoAninhadaEmAggregate_DeveRetornarMensagemDeNegocio()
    {
        var (resultado, clienteId) = await TentarCriarComFalhaAsync(
            new DbUpdateException("falha de persistência", new AggregateException(ViolacaoPostgres())));

        Assert.False(resultado.Success);
        Assert.Equal(MensagemConflitoPedidoAberto, resultado.Message);
        Assert.Empty(await _service.ListarPorClienteAsync(clienteId));
    }

    [Fact]
    public async Task CriarOuObterAbertoAsync_ExcecaoNaoRelacionada_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync("Produto", idCategoria);
        var servico = CriarServicoComFalha(
            new InvalidOperationException("falha não relacionada"),
            falharNoSaveChanges: true);

        await Assert.ThrowsAsync<InvalidOperationException>(() => servico.CriarOuObterAbertoAsync(
            clienteId,
            Previsao(),
            new[] { NovoItemCriacao(produtoId) }));

        Assert.Empty(await _service.ListarPorClienteAsync(clienteId));
    }

    [Fact]
    public async Task ReabrirAsync_ViolacaoDoIndiceSemWrapper_DeveRetornarMensagemDeNegocio()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoEntregue = await SeedPedidoAsync(
            clienteId,
            dataPedido: new DateTime(2026, 1, 2),
            dataEntrega: new DateTime(2026, 1, 5));
        var servico = CriarServicoComFalha(ViolacaoPostgres(), falharNoSaveChanges: false);

        var resultado = await servico.ReabrirAsync(pedidoEntregue, "Correção de dados");

        Assert.False(resultado.Success);
        Assert.Equal(MensagemConflitoPedidoAberto, resultado.Message);
        var persistido = await ObterPedidoPersistidoAsync(pedidoEntregue);
        Assert.NotNull(persistido.DataPedido);
        Assert.NotNull(persistido.DataEntrega);
        Assert.Null(persistido.DataReabertura);
    }

    [Fact]
    public async Task ReabrirAsync_ViolacaoDoIndice_DeveRetornarMensagemSemAlterarOsPedidos()
    {
        var clienteReabertura = await SeedClienteAsync("Reabertura");
        var clienteAberto = await SeedClienteAsync("Aberto");
        var pedidoEntregue = await SeedPedidoAsync(
            clienteReabertura,
            dataPedido: new DateTime(2026, 1, 2),
            dataEntrega: new DateTime(2026, 1, 5));
        var pedidoAberto = await SeedPedidoAsync(clienteAberto, dataCriacao: new DateTime(2026, 2, 1));
        var servico = CriarServicoComFalha(
            new DbUpdateException("falha de persistência", ViolacaoPostgres()),
            falharNoSaveChanges: false);

        var resultado = await servico.ReabrirAsync(pedidoEntregue, "Correção de dados");

        Assert.False(resultado.Success);
        Assert.Equal(MensagemConflitoPedidoAberto, resultado.Message);
        var persistidoEntregue = await ObterPedidoPersistidoAsync(pedidoEntregue);
        Assert.NotNull(persistidoEntregue.DataPedido);
        Assert.NotNull(persistidoEntregue.DataEntrega);
        Assert.Null(persistidoEntregue.DataReabertura);
        var persistidoAberto = await ObterPedidoPersistidoAsync(pedidoAberto);
        Assert.Null(persistidoAberto.DataPedido);
        Assert.Null(persistidoAberto.DataEntrega);
    }

    [Fact]
    public async Task ReabrirAsync_OutraViolacaoDeConstraint_DevePropagar()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoEntregue = await SeedPedidoAsync(
            clienteId,
            dataPedido: new DateTime(2026, 1, 2),
            dataEntrega: new DateTime(2026, 1, 5));
        var servico = CriarServicoComFalha(
            new DbUpdateException(
                "falha de persistência",
                ViolacaoPostgres(constraintName: "IX_Outro_Indice")),
            falharNoSaveChanges: false);

        await Assert.ThrowsAsync<DbUpdateException>(
            () => servico.ReabrirAsync(pedidoEntregue, "Correção de dados"));

        var persistido = await ObterPedidoPersistidoAsync(pedidoEntregue);
        Assert.NotNull(persistido.DataEntrega);
        Assert.Null(persistido.DataReabertura);
    }
}
