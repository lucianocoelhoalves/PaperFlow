using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PaperFlow.Models;
using PaperFlow.Validators;

namespace PaperFlow.Services;

public sealed class PedidoService : IPedidoService
{
    private const string IndicePedidoAbertoPorCliente = "IX_Pedido_IdCliente_DataPedido_EmAberto";
    private const string MensagemConflitoPedidoAberto = "Já existe um pedido em aberto para este cliente.";

    private readonly IDbContextFactory<PaperFlowContext> _factory;
    private readonly PedidoValidator _validator;
    private readonly IAppClock _clock;

    public PedidoService(IDbContextFactory<PaperFlowContext> factory, PedidoValidator validator, IAppClock clock)
    {
        _factory = factory;
        _validator = validator;
        _clock = clock;
    }

    public async Task<IReadOnlyList<PedidoModel>> ListarAsync()
    {
        await using var context = await _factory.CreateDbContextAsync();
        return await context.Pedidos
            .AsNoTracking()
            .Include(pedido => pedido.Cliente)
            .Include(pedido => pedido.ItensPedido)
            .OrderByDescending(pedido => pedido.DataCriacao ?? pedido.DataPedido)
            .ThenByDescending(pedido => pedido.IdPedido)
            .ToListAsync();
    }

    public async Task<IReadOnlyList<PedidoModel>> ListarPorClienteAsync(int clienteId)
    {
        await using var context = await _factory.CreateDbContextAsync();
        return await context.Pedidos
            .AsNoTracking()
            .Include(pedido => pedido.Cliente)
            .Include(pedido => pedido.ItensPedido)
            .Where(pedido => pedido.IdCliente == clienteId)
            .OrderByDescending(pedido => pedido.DataCriacao ?? pedido.DataPedido)
            .ThenByDescending(pedido => pedido.IdPedido)
            .ToListAsync();
    }

    public async Task<PedidoModel> ObterAsync(int id)
    {
        await using var context = await _factory.CreateDbContextAsync();
        return await context.Pedidos
            .AsNoTracking()
            .Include(pedido => pedido.Cliente)
            .Include(pedido => pedido.ItensPedido)
            .ThenInclude(item => item.Produto)
            .FirstOrDefaultAsync(pedido => pedido.IdPedido == id);
    }

    public Task<ServiceResult<PedidoModel>> CriarOuObterAbertoAsync(int clienteId, DateTime? dataPrevisaoEntrega) =>
        CriarOuObterAbertoAsync(clienteId, dataPrevisaoEntrega, Array.Empty<CriarPedidoItemRequest>());

    public async Task<ServiceResult<PedidoModel>> CriarOuObterAbertoAsync(
        int clienteId, DateTime? dataPrevisaoEntrega, IReadOnlyList<CriarPedidoItemRequest> itens)
    {
        var erros = _validator.ValidateCriacao(clienteId, dataPrevisaoEntrega, itens);
        if (erros.HasErrors)
        {
            return ServiceResult<PedidoModel>.Fail("Revise os campos destacados.", erros.ToDictionary());
        }

        await using var context = await _factory.CreateDbContextAsync();
        await using var transacao = await context.Database.BeginTransactionAsync();

        if (!await context.Clientes.AnyAsync(cliente => cliente.IdUsuario == clienteId))
        {
            return ServiceResult<PedidoModel>.Fail("Cliente não encontrado.");
        }

        foreach (var idProduto in itens.Select(item => item.IdProduto).Distinct())
        {
            if (!await context.Produtos.AnyAsync(produto => produto.IdProduto == idProduto))
            {
                erros.AddError("ItensPedido", "Produto informado em um dos itens não foi encontrado.");
                return ServiceResult<PedidoModel>.Fail("Revise os campos destacados.", erros.ToDictionary());
            }
        }

        var aberto = await context.Pedidos.FirstOrDefaultAsync(pedido =>
            pedido.IdCliente == clienteId && !pedido.DataPedido.HasValue);

        if (aberto != null)
        {
            aberto.DataPrevisaoEntrega = PaperFlowTime.Normalize(dataPrevisaoEntrega.Value);

            foreach (var item in itens)
            {
                var atual = await context.ItensPedidos.FindAsync(aberto.IdPedido, item.IdProduto);
                if (atual == null)
                {
                    context.ItensPedidos.Add(new ItemPedidoModel
                    {
                        IdPedido = aberto.IdPedido,
                        IdProduto = item.IdProduto,
                        Quantidade = item.Quantidade,
                        ValorUnitario = item.ValorUnitario
                    });
                }
                else
                {
                    atual.Quantidade = item.Quantidade;
                    atual.ValorUnitario = item.ValorUnitario;
                }
            }

            try
            {
                await context.SaveChangesAsync();
                aberto.ValorTotal = await context.ItensPedidos
                    .Where(item => item.IdPedido == aberto.IdPedido)
                    .SumAsync(item => item.Quantidade * item.ValorUnitario);
                await context.SaveChangesAsync();
                await transacao.CommitAsync();
                return ServiceResult<PedidoModel>.Ok(aberto, "Itens adicionados ao pedido em aberto com sucesso.");
            }
            catch (DbUpdateException ex) when (EhConflitoPedidoAberto(ex))
            {
                return ServiceResult<PedidoModel>.Fail(MensagemConflitoPedidoAberto);
            }
            catch (DbUpdateException ex) when (!EhFalhaNpgsql(ex))
            {
                return ServiceResult<PedidoModel>.Fail("Não foi possível atualizar o pedido em aberto.");
            }
        }

        var pedido = new PedidoModel
        {
            IdCliente = clienteId,
            ValorTotal = itens.Sum(item => item.Quantidade * item.ValorUnitario),
            DataCriacao = _clock.Now,
            DataPedido = null,
            DataPrevisaoEntrega = PaperFlowTime.Normalize(dataPrevisaoEntrega.Value),
            DataEntrega = null
        };

        foreach (var item in itens)
        {
            pedido.ItensPedido.Add(new ItemPedidoModel
            {
                IdProduto = item.IdProduto,
                Quantidade = item.Quantidade,
                ValorUnitario = item.ValorUnitario
            });
        }

        try
        {
            context.Pedidos.Add(pedido);
            await context.SaveChangesAsync();
            await transacao.CommitAsync();
            return ServiceResult<PedidoModel>.Ok(pedido, "Pedido aberto criado com sucesso");
        }
        catch (DbUpdateException ex) when (EhConflitoPedidoAberto(ex))
        {
            return ServiceResult<PedidoModel>.Fail(MensagemConflitoPedidoAberto);
        }
        catch (DbUpdateException ex) when (!EhFalhaNpgsql(ex))
        {
            return ServiceResult<PedidoModel>.Fail("Não foi possível criar o pedido.");
        }
    }

    public async Task<ServiceResult> AtualizarPrevisaoEntregaAsync(int id, DateTime? dataPrevisaoEntrega)
    {
        var erros = _validator.ValidatePrevisaoEntrega(dataPrevisaoEntrega);
        if (erros.HasErrors)
        {
            return ServiceResult.Fail("Revise os campos destacados.", erros.ToDictionary());
        }

        var dataPrevisao = PaperFlowTime.Normalize(dataPrevisaoEntrega.Value);

        await using var context = await _factory.CreateDbContextAsync();

        try
        {
            var registros = await context.Pedidos
                .Where(pedido => pedido.IdPedido == id && !pedido.DataPedido.HasValue)
                .ExecuteUpdateAsync(setters => setters.SetProperty(pedido => pedido.DataPrevisaoEntrega, dataPrevisao));

            if (registros > 0)
            {
                return ServiceResult.Ok("Previsão de entrega atualizada com sucesso.");
            }

            var pedido = await context.Pedidos
                .AsNoTracking()
                .FirstOrDefaultAsync(item => item.IdPedido == id);

            if (pedido == null)
            {
                return ServiceResult.Fail("Pedido não encontrado.");
            }

            return ServiceResult.Fail("A data de previsão de entrega só pode ser alterada em pedidos em aberto.");
        }
        catch (DbUpdateException ex) when (!EhFalhaNpgsql(ex))
        {
            return ServiceResult.Fail("Não foi possível atualizar a previsão de entrega.");
        }
        catch (DbException ex) when (!EhFalhaNpgsql(ex))
        {
            return ServiceResult.Fail("Não foi possível atualizar a previsão de entrega.");
        }
    }

    public async Task<ServiceResult> ExcluirAsync(int id)
    {
        await using var context = await _factory.CreateDbContextAsync();

        try
        {
            var registros = await context.Pedidos
                .Where(pedido => pedido.IdPedido == id && !pedido.DataPedido.HasValue)
                .ExecuteDeleteAsync();

            if (registros > 0)
            {
                return ServiceResult.Ok("Pedido excluído com sucesso.");
            }

            var pedido = await context.Pedidos
                .AsNoTracking()
                .FirstOrDefaultAsync(item => item.IdPedido == id);

            if (pedido == null)
            {
                return ServiceResult.Fail("Pedido não encontrado.");
            }

            var erros = _validator.ValidateExclusao(false);
            return ServiceResult.Fail("Não foi possível excluir o pedido.", erros.ToDictionary());
        }
        catch (DbUpdateException ex) when (!EhFalhaNpgsql(ex))
        {
            return ServiceResult.Fail("Não foi possível excluir o pedido.");
        }
        catch (DbException ex) when (!EhFalhaNpgsql(ex))
        {
            return ServiceResult.Fail("Não foi possível excluir o pedido.");
        }
    }

    public async Task<ServiceResult> FecharAsync(int id)
    {
        await using var context = await _factory.CreateDbContextAsync();
        await using var transacao = await context.Database.BeginTransactionAsync();

        var pedido = await context.Pedidos
            .Include(item => item.ItensPedido)
            .ThenInclude(item => item.Produto)
            .FirstOrDefaultAsync(item => item.IdPedido == id);

        if (pedido == null)
        {
            return ServiceResult.Fail("Pedido não encontrado.");
        }

        if (pedido.DataPedido.HasValue)
        {
            return ServiceResult.Fail("Este pedido já foi fechado.");
        }

        var erros = _validator.ValidateFechamento(pedido.ItensPedido.Count);

        if (pedido.ItensPedido.Any(item => item.Produto == null))
        {
            erros.AddError("ItensPedido", "Produto vinculado a um dos itens do pedido não foi encontrado.");
        }

        if (erros.HasErrors)
        {
            var detalhes = string.Join(" ", erros.Values.SelectMany(mensagens => mensagens));
            var mensagem = string.IsNullOrWhiteSpace(detalhes)
                ? "Não foi possível fechar o pedido."
                : $"Não foi possível fechar o pedido. {detalhes}";

            return ServiceResult.Fail(mensagem, erros.ToDictionary());
        }

        try
        {
            var dataPedido = _clock.Now;
            var registros = await context.Pedidos
                .Where(item => item.IdPedido == id && !item.DataPedido.HasValue)
                .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.DataPedido, dataPedido));

            if (registros == 0)
            {
                return ServiceResult.Fail("Este pedido já foi fechado.");
            }

            await transacao.CommitAsync();
            return ServiceResult.Ok("Pedido fechado com sucesso.");
        }
        catch (DbUpdateException ex) when (!EhFalhaNpgsql(ex))
        {
            return ServiceResult.Fail("Não foi possível fechar o pedido.");
        }
        catch (DbException ex) when (!EhFalhaNpgsql(ex))
        {
            return ServiceResult.Fail("Não foi possível fechar o pedido.");
        }
    }

    public async Task<ServiceResult> EntregarAsync(int idPedido, DateTime? dataEntrega)
    {
        var erros = _validator.ValidateEntrega(dataEntrega);
        if (erros.HasErrors)
        {
            return ServiceResult.Fail("Revise os campos destacados.", erros.ToDictionary());
        }

        var dataEntregaNormalizada = PaperFlowTime.Normalize(dataEntrega.Value.Date);

        await using var context = await _factory.CreateDbContextAsync();

        try
        {
            var registros = await context.Pedidos
                .Where(pedido => pedido.IdPedido == idPedido && pedido.DataPedido.HasValue && !pedido.DataEntrega.HasValue)
                .ExecuteUpdateAsync(setters => setters.SetProperty(pedido => pedido.DataEntrega, dataEntregaNormalizada));

            if (registros > 0)
            {
                return ServiceResult.Ok("Entrega registrada com sucesso.");
            }

            var pedido = await context.Pedidos
                .AsNoTracking()
                .FirstOrDefaultAsync(item => item.IdPedido == idPedido);

            if (pedido == null)
            {
                return ServiceResult.Fail("Pedido não encontrado.");
            }

            return !pedido.DataPedido.HasValue
                ? ServiceResult.Fail("Feche o pedido antes de registrar a entrega.")
                : ServiceResult.Fail("Este pedido já foi entregue.");
        }
        catch (DbUpdateException ex) when (!EhFalhaNpgsql(ex))
        {
            return ServiceResult.Fail("Não foi possível registrar a entrega.");
        }
        catch (DbException ex) when (!EhFalhaNpgsql(ex))
        {
            return ServiceResult.Fail("Não foi possível registrar a entrega.");
        }
    }

    public async Task<ServiceResult> ReabrirAsync(int idPedido, string motivo)
    {
        var erros = _validator.ValidateReabertura(motivo);
        if (erros.HasErrors)
        {
            return ServiceResult.Fail("Revise os campos destacados.", erros.ToDictionary());
        }

        var motivoNormalizado = motivo.Trim();

        await using var context = await _factory.CreateDbContextAsync();

        try
        {
            var registros = await context.Pedidos
                .Where(pedido => pedido.IdPedido == idPedido && pedido.DataEntrega.HasValue)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(pedido => pedido.DataEntrega, (DateTime?)null)
                    .SetProperty(pedido => pedido.DataPedido, (DateTime?)null)
                    .SetProperty(pedido => pedido.DataReabertura, (DateTime?)_clock.Now)
                    .SetProperty(pedido => pedido.MotivoReabertura, motivoNormalizado));

            if (registros > 0)
            {
                return ServiceResult.Ok("Pedido reaberto com sucesso.");
            }

            var pedido = await context.Pedidos
                .AsNoTracking()
                .FirstOrDefaultAsync(item => item.IdPedido == idPedido);

            if (pedido == null)
            {
                return ServiceResult.Fail("Pedido não encontrado.");
            }

            return ServiceResult.Fail("Somente pedidos entregues podem ser reabertos.");
        }
        catch (PostgresException ex) when (EhConflitoPedidoAberto(ex))
        {
            return ServiceResult.Fail(MensagemConflitoPedidoAberto);
        }
        catch (DbUpdateException ex) when (EhConflitoPedidoAberto(ex))
        {
            return ServiceResult.Fail(MensagemConflitoPedidoAberto);
        }
        catch (DbUpdateException ex) when (!EhFalhaNpgsql(ex))
        {
            return ServiceResult.Fail("Não foi possível reabrir o pedido.");
        }
        catch (DbException ex) when (!EhFalhaNpgsql(ex))
        {
            return ServiceResult.Fail("Não foi possível reabrir o pedido.");
        }
    }

    private static bool EhConflitoPedidoAberto(PostgresException exception) =>
        exception.SqlState == PostgresErrorCodes.UniqueViolation
        && string.Equals(exception.ConstraintName, IndicePedidoAbertoPorCliente, StringComparison.Ordinal);

    private static bool EhConflitoPedidoAberto(DbUpdateException exception)
    {
        var pendentes = new Stack<Exception>();
        var visitados = new HashSet<Exception>();
        pendentes.Push(exception);

        while (pendentes.Count > 0)
        {
            var atual = pendentes.Pop();
            if (!visitados.Add(atual))
            {
                continue;
            }

            if (atual is PostgresException postgres && EhConflitoPedidoAberto(postgres))
            {
                return true;
            }

            if (atual.InnerException != null)
            {
                pendentes.Push(atual.InnerException);
            }

            if (atual is AggregateException aggregate)
            {
                foreach (var interna in aggregate.InnerExceptions)
                {
                    pendentes.Push(interna);
                }
            }
        }

        return false;
    }

    private static bool EhFalhaNpgsql(Exception exception)
    {
        var pendentes = new Stack<Exception>();
        var visitados = new HashSet<Exception>();
        pendentes.Push(exception);

        while (pendentes.Count > 0)
        {
            var atual = pendentes.Pop();
            if (!visitados.Add(atual))
            {
                continue;
            }

            if (atual is NpgsqlException)
            {
                return true;
            }

            if (atual.InnerException != null)
            {
                pendentes.Push(atual.InnerException);
            }

            if (atual is AggregateException aggregate)
            {
                foreach (var interna in aggregate.InnerExceptions)
                {
                    pendentes.Push(interna);
                }
            }
        }

        return false;
    }
}
