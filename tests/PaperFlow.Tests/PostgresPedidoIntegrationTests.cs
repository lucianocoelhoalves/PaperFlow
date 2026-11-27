using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class PostgresPedidoIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan TempoLimite = TimeSpan.FromSeconds(10);
    private const string IndicePedidoAberto = "IX_Pedido_IdCliente_DataPedido_EmAberto";
    private const string IndiceMotivoTeste = "IX_Teste_MotivoReabertura";
    private const string RestricaoCheckTeste = "CK_Teste_MotivoNaoBloqueado";
    private const string MensagemConflitoPedidoAberto = "Já existe um pedido em aberto para este cliente.";

    private PostgresTestDatabase _database = null!;
    private PedidoService _service = null!;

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

    public async Task InitializeAsync()
    {
        _database = await PostgresTestDatabase.CreateAsync();
        _service = new PedidoService(_database.Factory, new PedidoValidator(), new TestAppClock());
    }

    public Task DisposeAsync() =>
        AguardarAsync(_database.DisposeAsync().AsTask(), "descarte do banco PostgreSQL de teste");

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

    private static CriarPedidoItemRequest NovoItem(int produtoId) =>
        new()
        {
            IdProduto = produtoId,
            Quantidade = 1,
            ValorUnitario = 10
        };

    private async Task<int> SeedClienteAsync()
    {
        var cliente = NovoCliente();
        await _database.SeedAsync(cliente);
        return cliente.IdUsuario;
    }

    private async Task<int> SeedProdutoAsync()
    {
        var categoria = new CategoriaModel { Nome = "Categoria" };
        await _database.SeedAsync(categoria);
        var produto = new ProdutoModel
        {
            Nome = "Produto",
            IdCategoria = categoria.IdCategoria,
            Preco = 10
        };
        await _database.SeedAsync(produto);
        return produto.IdProduto;
    }

    private async Task<int> SeedPedidoAsync(
        int clienteId,
        DateTime? dataCriacao = null,
        DateTime? dataPedido = null,
        DateTime? dataEntrega = null,
        string? motivoReabertura = null)
    {
        var pedido = new PedidoModel
        {
            IdCliente = clienteId,
            DataCriacao = dataCriacao,
            DataPedido = dataPedido,
            DataPrevisaoEntrega = Previsao(),
            DataEntrega = dataEntrega,
            ValorTotal = 0
        };

        if (motivoReabertura != null)
        {
            pedido.MotivoReabertura = motivoReabertura;
        }

        await _database.SeedAsync(pedido);
        return pedido.IdPedido;
    }

    private async Task<PedidoModel> ObterPedidoAsync(int id)
    {
        await using var context = _database.CreateContext();
        return await context.Pedidos.AsNoTracking().SingleAsync(pedido => pedido.IdPedido == id);
    }

    private async Task<int> ContarPedidosAbertosAsync(int clienteId)
    {
        await using var context = _database.CreateContext();
        return await context.Pedidos.CountAsync(pedido =>
            pedido.IdCliente == clienteId && !pedido.DataPedido.HasValue);
    }

    [Fact]
    public async Task Migracao_DeveCriarIndiceUnicoParcialNoPostgres()
    {
        await using var context = _database.CreateContext();
        var definicoes = await context.Database
            .SqlQueryRaw<string>(
                $"SELECT indexdef FROM pg_indexes WHERE schemaname = current_schema() AND indexname = '{IndicePedidoAberto}'")
            .ToListAsync();

        var definicao = Assert.Single(definicoes);
        Assert.Contains("UNIQUE", definicao, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"IdCliente\"", definicao, StringComparison.Ordinal);
        Assert.Contains("IS NULL", definicao, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CriarOuObterAbertoAsync_ConcorrenciaReal_DeveRetornarMensagemDeNegocio()
    {
        var clienteId = await SeedClienteAsync();
        var produtoId = await SeedProdutoAsync();
        using var barreira = new BarreiraConsultaPedidoAberto(TempoLimite);
        var servico = new PedidoService(
            new FabricaComInterceptador(_database.Options, barreira),
            new PedidoValidator(),
            new TestAppClock());

        var tentativas = new[]
        {
            Task.Run(() => servico.CriarOuObterAbertoAsync(clienteId, Previsao(), new[] { NovoItem(produtoId) })),
            Task.Run(() => servico.CriarOuObterAbertoAsync(clienteId, Previsao(), new[] { NovoItem(produtoId) }))
        };

        try
        {
            await AguardarAsync(barreira.Alcancado, "barreira de consulta de pedido aberto");
        }
        finally
        {
            barreira.Liberar();
        }

        var resultados = await AguardarAsync(
            Task.WhenAll(tentativas),
            "duas chamadas de CriarOuObterAbertoAsync concorrentes");
        Assert.Equal(1, resultados.Count(resultado => resultado.Success));
        Assert.Equal(1, resultados.Count(resultado =>
            !resultado.Success && resultado.Message == MensagemConflitoPedidoAberto));
        Assert.Equal(1, await ContarPedidosAbertosAsync(clienteId));
    }

    [Fact]
    public async Task FecharAsync_ConcorrenciaReal_DevePermitirUmaUnicaTransicao()
    {
        var clienteId = await SeedClienteAsync();
        var produtoId = await SeedProdutoAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 1, 1));
        await _database.SeedAsync(new ItemPedidoModel
        {
            IdPedido = pedidoId,
            IdProduto = produtoId,
            Quantidade = 1,
            ValorUnitario = 10
        });
        using var barreira = new BarreiraConcorrenciaPedido(
            TempoLimite,
            BarreiraConcorrenciaPedido.EhAtualizacaoDataPedido,
            BarreiraConcorrenciaPedido.EhSelecaoPedido);
        var servico = new PedidoService(
            new FabricaComInterceptador(_database.Options, barreira),
            new PedidoValidator(),
            new TestAppClock());

        var tentativas = new[]
        {
            Task.Run(() => servico.FecharAsync(pedidoId)),
            Task.Run(() => servico.FecharAsync(pedidoId))
        };

        try
        {
            await AguardarAsync(barreira.PrimeiraEscritaAlcancada, "primeira atualização de fechamento");
            await AguardarAsync(barreira.SegundaLeituraAlcancada, "segunda leitura de fechamento");
        }
        finally
        {
            barreira.LiberarPrimeiraEscrita();
        }

        var resultados = await AguardarAsync(
            Task.WhenAll(tentativas),
            "duas chamadas de FecharAsync concorrentes");

        Assert.Single(resultados, resultado => resultado.Success);
        Assert.Single(resultados, resultado =>
            !resultado.Success && resultado.Message == "Este pedido já foi fechado.");
        var pedido = await ObterPedidoAsync(pedidoId);
        Assert.NotNull(pedido.DataPedido);
        await using var context = _database.CreateContext();
        Assert.Single(await context.ItensPedidos
            .AsNoTracking()
            .Where(item => item.IdPedido == pedidoId)
            .ToListAsync());
    }

    [Fact]
    public async Task AtualizarPrevisaoEntregaAsync_ConcorrenciaComFechamento_DeveSerBloqueada()
    {
        var clienteId = await SeedClienteAsync();
        var produtoId = await SeedProdutoAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 1, 1));
        await _database.SeedAsync(new ItemPedidoModel
        {
            IdPedido = pedidoId,
            IdProduto = produtoId,
            Quantidade = 1,
            ValorUnitario = 10
        });
        var novaPrevisao = new DateTime(2026, 12, 11, 9, 0, 0, DateTimeKind.Unspecified);
        using var barreira = new BarreiraConcorrenciaPedido(
            TempoLimite,
            BarreiraConcorrenciaPedido.EhAtualizacaoPrevisaoEntrega,
            BarreiraConcorrenciaPedido.EhSelecaoPedido,
            leiturasParaSinalizar: 1);
        var servico = new PedidoService(
            new FabricaComInterceptador(_database.Options, barreira),
            new PedidoValidator(),
            new TestAppClock());

        var previsao = Task.Run(() => servico.AtualizarPrevisaoEntregaAsync(pedidoId, novaPrevisao));
        await AguardarAsync(barreira.PrimeiraEscritaAlcancada, "atualização de previsão de entrega");

        var fechamento = Task.Run(() => servico.FecharAsync(pedidoId));
        await AguardarAsync(barreira.SegundaLeituraAlcancada, "leitura do pedido no fechamento");
        var resultadoFechamento = await AguardarAsync(fechamento, "fechamento concorrente do pedido");
        barreira.LiberarPrimeiraEscrita();

        var resultadoPrevisao = await AguardarAsync(previsao, "atualização de previsão de entrega concorrente");

        Assert.True(resultadoFechamento.Success);
        Assert.False(resultadoPrevisao.Success);
        Assert.Equal(
            "A data de previsão de entrega só pode ser alterada em pedidos em aberto.",
            resultadoPrevisao.Message);
        var pedido = await ObterPedidoAsync(pedidoId);
        Assert.NotNull(pedido.DataPedido);
        Assert.Equal(Previsao(), pedido.DataPrevisaoEntrega);
    }

    [Fact]
    public async Task ExcluirAsync_ConcorrenciaComFechamento_DeveSerBloqueada()
    {
        var clienteId = await SeedClienteAsync();
        var produtoId = await SeedProdutoAsync();
        var pedidoId = await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 1, 1));
        await _database.SeedAsync(new ItemPedidoModel
        {
            IdPedido = pedidoId,
            IdProduto = produtoId,
            Quantidade = 1,
            ValorUnitario = 10
        });
        using var barreira = new BarreiraConcorrenciaPedido(
            TempoLimite,
            BarreiraConcorrenciaPedido.EhExclusaoPedido,
            BarreiraConcorrenciaPedido.EhSelecaoPedido,
            leiturasParaSinalizar: 1);
        var servico = new PedidoService(
            new FabricaComInterceptador(_database.Options, barreira),
            new PedidoValidator(),
            new TestAppClock());

        var exclusao = Task.Run(() => servico.ExcluirAsync(pedidoId));
        await AguardarAsync(barreira.PrimeiraEscritaAlcancada, "exclusão do pedido");

        var fechamento = Task.Run(() => servico.FecharAsync(pedidoId));
        await AguardarAsync(barreira.SegundaLeituraAlcancada, "leitura do pedido no fechamento");
        var resultadoFechamento = await AguardarAsync(fechamento, "fechamento concorrente do pedido");
        barreira.LiberarPrimeiraEscrita();

        var resultadoExclusao = await AguardarAsync(exclusao, "exclusão concorrente do pedido");

        Assert.True(resultadoFechamento.Success);
        Assert.False(resultadoExclusao.Success);
        Assert.Equal("Não foi possível excluir o pedido.", resultadoExclusao.Message);
        await using var context = _database.CreateContext();
        var pedido = await context.Pedidos.AsNoTracking().FirstOrDefaultAsync(item => item.IdPedido == pedidoId);
        Assert.NotNull(pedido);
        Assert.NotNull(pedido.DataPedido);
    }

    [Fact]
    public async Task ReabrirAsync_ConflitoRealDoIndice_DeveRetornarMensagemDeNegocio()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoEntregueId = await SeedPedidoAsync(
            clienteId,
            dataPedido: new DateTime(2026, 1, 2),
            dataEntrega: new DateTime(2026, 1, 5));
        var pedidoAbertoId = await SeedPedidoAsync(clienteId, dataCriacao: new DateTime(2026, 2, 1));

        var resultado = await _service.ReabrirAsync(pedidoEntregueId, "Correção de dados");

        Assert.False(resultado.Success);
        Assert.Equal(MensagemConflitoPedidoAberto, resultado.Message);
        var entregue = await ObterPedidoAsync(pedidoEntregueId);
        Assert.NotNull(entregue.DataPedido);
        Assert.NotNull(entregue.DataEntrega);
        Assert.Null(entregue.DataReabertura);
        Assert.Null((await ObterPedidoAsync(pedidoAbertoId)).DataPedido);
    }

    [Fact]
    public async Task ReabrirAsync_OutraViolacao23505_NaoDeveSerConvertida()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoEntregueId = await SeedPedidoAsync(
            clienteId,
            dataPedido: new DateTime(2026, 1, 2),
            dataEntrega: new DateTime(2026, 1, 5));
        await SeedPedidoAsync(
            clienteId,
            dataPedido: new DateTime(2026, 1, 3),
            dataEntrega: new DateTime(2026, 1, 6),
            motivoReabertura: "Correção de dados");

        await _database.ExecuteSqlAsync(
            $"CREATE UNIQUE INDEX \"{IndiceMotivoTeste}\" ON \"Pedido\" (\"MotivoReabertura\") WHERE \"MotivoReabertura\" IS NOT NULL");

        var excecao = await Assert.ThrowsAsync<PostgresException>(
            () => _service.ReabrirAsync(pedidoEntregueId, "Correção de dados"));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, excecao.SqlState);
        Assert.Equal(IndiceMotivoTeste, excecao.ConstraintName);
    }

    [Fact]
    public async Task ReabrirAsync_OutraPostgresException_PermanecePropagada()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoEntregueId = await SeedPedidoAsync(
            clienteId,
            dataPedido: new DateTime(2026, 1, 2),
            dataEntrega: new DateTime(2026, 1, 5));

        await _database.ExecuteSqlAsync(
            $"ALTER TABLE \"Pedido\" ADD CONSTRAINT \"{RestricaoCheckTeste}\" CHECK (\"MotivoReabertura\" IS DISTINCT FROM 'Bloqueado')");

        var excecao = await Assert.ThrowsAsync<PostgresException>(
            () => _service.ReabrirAsync(pedidoEntregueId, "Bloqueado"));

        Assert.Equal("23514", excecao.SqlState);
        Assert.Equal(RestricaoCheckTeste, excecao.ConstraintName);
    }

    [Fact]
    public async Task ReabrirAsync_Sucesso_NaoDeveSerAlterado()
    {
        var clienteId = await SeedClienteAsync();
        var pedidoEntregueId = await SeedPedidoAsync(
            clienteId,
            dataPedido: new DateTime(2026, 1, 2),
            dataEntrega: new DateTime(2026, 1, 5));

        var resultado = await _service.ReabrirAsync(pedidoEntregueId, "Correção de dados");

        Assert.True(resultado.Success);
        Assert.Equal("Pedido reaberto com sucesso.", resultado.Message);
        var pedido = await ObterPedidoAsync(pedidoEntregueId);
        Assert.Null(pedido.DataPedido);
        Assert.Null(pedido.DataEntrega);
        Assert.NotNull(pedido.DataReabertura);
        Assert.Equal("Correção de dados", pedido.MotivoReabertura);
        Assert.Equal(1, await ContarPedidosAbertosAsync(clienteId));
    }

    private sealed class BarreiraConsultaPedidoAberto : DbCommandInterceptor, IDisposable
    {
        private readonly TaskCompletionSource _alcancado = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _liberar = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationTokenSource _prazo;
        private int _consultas;

        public BarreiraConsultaPedidoAberto(TimeSpan tempoLimite) =>
            _prazo = new CancellationTokenSource(tempoLimite);

        public Task Alcancado => _alcancado.Task;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (!EhConsultaPedidoAberto(command.CommandText))
            {
                return result;
            }

            var ordem = Interlocked.Increment(ref _consultas);
            if (ordem > 2)
            {
                return result;
            }

            if (ordem == 2)
            {
                _alcancado.TrySetResult();
            }

            using var ligacao = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _prazo.Token);
            try
            {
                await _liberar.Task.WaitAsync(ligacao.Token);
            }
            catch (OperationCanceledException ex) when (_prazo.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException(
                    "Tempo limite excedido na barreira de consulta de pedido aberto.",
                    ex);
            }

            return result;
        }

        public void Liberar() => _liberar.TrySetResult();

        public void Dispose() => _prazo.Dispose();

        private static bool EhConsultaPedidoAberto(string sql) =>
            sql.Contains("SELECT", StringComparison.OrdinalIgnoreCase)
            && sql.Contains("\"Pedido\"", StringComparison.Ordinal)
            && sql.Contains("IS NULL", StringComparison.OrdinalIgnoreCase);
    }
}
