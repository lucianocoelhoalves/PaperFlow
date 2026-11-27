using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class PostgresItemPedidoIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan TempoLimite = TimeSpan.FromSeconds(10);

    private PostgresTestDatabase _database = null!;

    private static async Task<T> AguardarAsync<T>(Task<T> tarefa, string operacao)
    {
        try
        {
            return await tarefa.WaitAsync(TempoLimite);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"Tempo limite excedido ao aguardar {operacao}.", ex);
        }
    }

    private static async Task AguardarAsync(Task tarefa, string operacao)
    {
        try
        {
            await tarefa.WaitAsync(TempoLimite);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"Tempo limite excedido ao aguardar {operacao}.", ex);
        }
    }

    public async Task InitializeAsync() => _database = await PostgresTestDatabase.CreateAsync();

    public Task DisposeAsync() =>
        AguardarAsync(_database.DisposeAsync().AsTask(), "descarte do banco PostgreSQL de teste");

    private async Task<int> SeedClienteAsync()
    {
        var cliente = new ClienteModel
        {
            Nome = "Cliente",
            Email = "cliente@teste.com",
            Senha = "senha-teste",
            CPF = "12345678901234",
            DataNascimento = new DateTime(1990, 1, 1)
        };
        await _database.SeedAsync(cliente);
        return cliente.IdUsuario;
    }

    private async Task<int> SeedCategoriaAsync()
    {
        var categoria = new CategoriaModel { Nome = "Categoria" };
        await _database.SeedAsync(categoria);
        return categoria.IdCategoria;
    }

    private async Task<int> SeedProdutoAsync(string nome, int categoriaId, double preco)
    {
        var produto = new ProdutoModel
        {
            Nome = nome,
            IdCategoria = categoriaId,
            Preco = preco
        };
        await _database.SeedAsync(produto);
        return produto.IdProduto;
    }

    private async Task<int> SeedPedidoAsync(int clienteId)
    {
        var pedido = new PedidoModel
        {
            IdCliente = clienteId,
            DataCriacao = new DateTime(2026, 1, 1),
            ValorTotal = 0
        };
        await _database.SeedAsync(pedido);
        return pedido.IdPedido;
    }

    private async Task SeedItemAsync(int pedidoId, int produtoId, int quantidade, double valorUnitario) =>
        await _database.SeedAsync(new ItemPedidoModel
        {
            IdPedido = pedidoId,
            IdProduto = produtoId,
            Quantidade = quantidade,
            ValorUnitario = valorUnitario
        });

    private async Task<PedidoModel> ObterPedidoAsync(int id)
    {
        await using var context = _database.CreateContext();
        return await context.Pedidos.AsNoTracking().SingleAsync(pedido => pedido.IdPedido == id);
    }

    private async Task<List<ItemPedidoModel>> ObterItensAsync(int pedidoId)
    {
        await using var context = _database.CreateContext();
        return await context.ItensPedidos
            .AsNoTracking()
            .Where(item => item.IdPedido == pedidoId)
            .ToListAsync();
    }

    [Fact]
    public async Task SalvarAsync_ConcorrenciaReal_DeveCalcularValorTotalCompleto()
    {
        var clienteId = await SeedClienteAsync();
        var categoriaId = await SeedCategoriaAsync();
        var produtoUmId = await SeedProdutoAsync("Produto 1", categoriaId, 10);
        var produtoDoisId = await SeedProdutoAsync("Produto 2", categoriaId, 20);
        var pedidoId = await SeedPedidoAsync(clienteId);
        using var barreira = new BarreiraConcorrenciaPedido(
            TempoLimite,
            BarreiraConcorrenciaPedido.EhAtualizacaoValorTotal,
            BarreiraConcorrenciaPedido.EhSelecaoItensParaTotal);
        var servico = new ItemPedidoService(
            new FabricaComInterceptador(_database.Options, barreira),
            new ItemPedidoValidator());

        var primeira = Task.Run(() => servico.SalvarAsync(new SalvarItemPedidoRequest
        {
            IdPedido = pedidoId,
            IdProduto = produtoUmId,
            Quantidade = 1,
            ValorUnitario = 10
        }));
        await AguardarAsync(barreira.PrimeiraEscritaAlcancada, "primeira atualização de ValorTotal");

        var segunda = Task.Run(() => servico.SalvarAsync(new SalvarItemPedidoRequest
        {
            IdPedido = pedidoId,
            IdProduto = produtoDoisId,
            Quantidade = 1,
            ValorUnitario = 20
        }));
        await AguardarAsync(barreira.SegundaLeituraIniciada, "segunda leitura do pedido para inclusão");
        barreira.LiberarPrimeiraEscrita();
        var resultadoSegunda = await AguardarAsync(segunda, "segunda inclusão concorrente de item");

        var resultadoPrimeira = await AguardarAsync(primeira, "primeira inclusão concorrente de item");

        Assert.True(resultadoPrimeira.Success);
        Assert.True(resultadoSegunda.Success);
        var itens = await ObterItensAsync(pedidoId);
        var pedido = await ObterPedidoAsync(pedidoId);
        Assert.Equal(2, itens.Count);
        Assert.Equal(itens.Sum(item => item.Quantidade * item.ValorUnitario), pedido.ValorTotal);
    }

    [Fact]
    public async Task FecharAsync_ConcorrenciaComSalvarItem_DeveRejeitarAlteracaoAposFechamento()
    {
        var clienteId = await SeedClienteAsync();
        var categoriaId = await SeedCategoriaAsync();
        var produtoInicialId = await SeedProdutoAsync("Produto inicial", categoriaId, 10);
        var produtoNovoId = await SeedProdutoAsync("Produto novo", categoriaId, 20);
        var pedidoId = await SeedPedidoAsync(clienteId);
        await SeedItemAsync(pedidoId, produtoInicialId, 1, 10);
        using var barreira = new BarreiraConcorrenciaPedido(
            TempoLimite,
            BarreiraConcorrenciaPedido.EhAtualizacaoDataPedido,
            BarreiraConcorrenciaPedido.EhSelecaoPedido);
        var fabrica = new FabricaComInterceptador(_database.Options, barreira);
        var servicoPedido = new PedidoService(fabrica, new PedidoValidator(), new TestAppClock());
        var servicoItem = new ItemPedidoService(fabrica, new ItemPedidoValidator());

        var fechamento = Task.Run(() => servicoPedido.FecharAsync(pedidoId));
        await AguardarAsync(barreira.PrimeiraEscritaAlcancada, "atualização de fechamento do pedido");

        var salvamento = Task.Run(() => servicoItem.SalvarAsync(new SalvarItemPedidoRequest
        {
            IdPedido = pedidoId,
            IdProduto = produtoNovoId,
            Quantidade = 1,
            ValorUnitario = 20
        }));
        await AguardarAsync(barreira.SegundaLeituraIniciada, "leitura do pedido na inclusão de item");
        barreira.LiberarPrimeiraEscrita();
        var resultadoFechamento = await AguardarAsync(fechamento, "fechamento concorrente do pedido");

        var resultadoSalvamento = await AguardarAsync(salvamento, "inclusão concorrente de item");

        Assert.True(resultadoFechamento.Success);
        Assert.False(resultadoSalvamento.Success);
        Assert.Equal("Não é possível alterar itens de um pedido fechado.", resultadoSalvamento.Message);
        var pedido = await ObterPedidoAsync(pedidoId);
        Assert.NotNull(pedido.DataPedido);
        Assert.Single(await ObterItensAsync(pedidoId));
    }

    [Fact]
    public async Task ExcluirPedidoAsync_ConcorrenciaComSalvarItem_NaoDeveDeadlock()
    {
        var clienteId = await SeedClienteAsync();
        var categoriaId = await SeedCategoriaAsync();
        var produtoInicialId = await SeedProdutoAsync("Produto inicial", categoriaId, 10);
        var produtoAlteradoId = await SeedProdutoAsync("Produto alterado", categoriaId, 20);
        var pedidoId = await SeedPedidoAsync(clienteId);
        await SeedItemAsync(pedidoId, produtoInicialId, 1, 10);
        await SeedItemAsync(pedidoId, produtoAlteradoId, 1, 20);

        using var barreira = new BarreiraDeadlockExclusaoPedidoItem(TempoLimite);
        var servicoItem = new ItemPedidoService(
            new FabricaComInterceptador(_database.Options, barreira),
            new ItemPedidoValidator());
        var servicoPedido = new PedidoService(
            new FabricaComInterceptador(_database.Options, barreira),
            new PedidoValidator(),
            new TestAppClock());

        var salvamento = Task.Run(() => servicoItem.SalvarAsync(new SalvarItemPedidoRequest
        {
            IdPedido = pedidoId,
            IdProduto = produtoAlteradoId,
            Quantidade = 2,
            ValorUnitario = 20
        }));
        await AguardarAsync(barreira.EscritaItemAlcancada, "escrita concorrente do item");

        var exclusao = Task.Run(() => servicoPedido.ExcluirAsync(pedidoId));
        await AguardarAsync(barreira.ExclusaoPedidoIniciada, "início da exclusão do pedido");
        await AguardarExclusaoPedidoBloqueadaAsync();

        barreira.LiberarEscritaItem();
        var resultadoSalvamento = await AguardarAsync(salvamento, "alteração concorrente de item");
        var resultadoExclusao = await AguardarAsync(exclusao, "exclusão concorrente do pedido");

        Assert.True(resultadoSalvamento.Success);
        Assert.True(resultadoExclusao.Success);
        await using var contexto = _database.CreateContext();
        Assert.False(await contexto.Pedidos.AnyAsync(pedido => pedido.IdPedido == pedidoId));
        Assert.Empty(await ObterItensAsync(pedidoId));
    }

    [Fact]
    public async Task ExcluirAsync_DuasExclusoesConcorrentes_DevePreservarUmItem()
    {
        var clienteId = await SeedClienteAsync();
        var categoriaId = await SeedCategoriaAsync();
        var produtoUmId = await SeedProdutoAsync("Produto 1", categoriaId, 10);
        var produtoDoisId = await SeedProdutoAsync("Produto 2", categoriaId, 20);
        var pedidoId = await SeedPedidoAsync(clienteId);
        await SeedItemAsync(pedidoId, produtoUmId, 1, 10);
        await SeedItemAsync(pedidoId, produtoDoisId, 1, 20);

        using var barreira = new BarreiraConcorrenciaPedido(
            TempoLimite,
            BarreiraConcorrenciaPedido.EhExclusaoItem,
            BarreiraConcorrenciaPedido.EhSelecaoPedido);
        var servico = new ItemPedidoService(
            new FabricaComInterceptador(_database.Options, barreira),
            new ItemPedidoValidator());

        var primeira = Task.Run(() => servico.ExcluirAsync(pedidoId, produtoUmId));
        await AguardarAsync(barreira.PrimeiraEscritaAlcancada, "primeira exclusão de item");

        var segunda = Task.Run(() => servico.ExcluirAsync(pedidoId, produtoDoisId));
        await AguardarAsync(barreira.SegundaLeituraIniciada, "segunda leitura do pedido");
        barreira.LiberarPrimeiraEscrita();

        var resultadoPrimeira = await AguardarAsync(primeira, "primeira exclusão concorrente de item");
        var resultadoSegunda = await AguardarAsync(segunda, "segunda exclusão concorrente de item");

        Assert.True(resultadoPrimeira.Success);
        Assert.False(resultadoSegunda.Success);
        Assert.Equal(
            "Não é possível remover o último item do pedido. Adicione pelo menos um item antes de remover este.",
            resultadoSegunda.Message);
        var itens = await ObterItensAsync(pedidoId);
        var item = Assert.Single(itens);
        Assert.Equal(produtoDoisId, item.IdProduto);
        Assert.Equal(item.Quantidade * item.ValorUnitario, (await ObterPedidoAsync(pedidoId)).ValorTotal);
    }

    private async Task AguardarExclusaoPedidoBloqueadaAsync()
    {
        using var prazo = new CancellationTokenSource(TempoLimite);
        await using var contexto = _database.CreateContext();
        var consulta = contexto.Database.SqlQueryRaw<int>(
            """
            SELECT COUNT(*)::int
            FROM pg_stat_activity
            WHERE datname = current_database()
              AND pid <> pg_backend_pid()
              AND query LIKE 'DELETE FROM "Pedido%'
              AND cardinality(pg_blocking_pids(pid)) > 0
            """);

        while (!prazo.IsCancellationRequested)
        {
            var bloqueios = await consulta.ToListAsync(prazo.Token);
            if (bloqueios.FirstOrDefault() > 0)
            {
                return;
            }

            await Task.Yield();
        }

        throw new TimeoutException("Tempo limite excedido ao aguardar bloqueio da exclusão do pedido.");
    }
}
