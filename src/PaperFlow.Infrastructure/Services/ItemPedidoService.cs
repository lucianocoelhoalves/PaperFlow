using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PaperFlow.Models;
using PaperFlow.Validators;

namespace PaperFlow.Services;

public sealed class ItemPedidoService : IItemPedidoService
{
    private readonly IDbContextFactory<PaperFlowContext> _factory;
    private readonly ItemPedidoValidator _validator;

    public ItemPedidoService(IDbContextFactory<PaperFlowContext> factory, ItemPedidoValidator validator)
    {
        _factory = factory;
        _validator = validator;
    }

    public async Task<IReadOnlyList<ItemPedidoModel>> ListarAsync(int pedidoId)
    {
        await using var context = await _factory.CreateDbContextAsync();
        return await context.ItensPedidos
            .AsNoTracking()
            .Include(item => item.Produto)
            .Where(item => item.IdPedido == pedidoId)
            .OrderBy(item => item.Produto.Nome)
            .ToListAsync();
    }

    public async Task<ItemPedidoModel> ObterAsync(int pedidoId, int produtoId)
    {
        await using var context = await _factory.CreateDbContextAsync();
        return await context.ItensPedidos
            .AsNoTracking()
            .Include(item => item.Produto)
            .FirstOrDefaultAsync(item => item.IdPedido == pedidoId && item.IdProduto == produtoId);
    }

    public async Task<IReadOnlyList<ProdutoModel>> ListarProdutosAsync()
    {
        await using var context = await _factory.CreateDbContextAsync();
        return await context.Produtos.AsNoTracking().OrderBy(produto => produto.Nome).ToListAsync();
    }

    public async Task<ServiceResult> SalvarAsync(SalvarItemPedidoRequest item)
    {
        var erros = _validator.Validate(item);
        if (erros.HasErrors)
        {
            return ServiceResult.Fail("Revise os campos destacados.", erros.ToDictionary());
        }

        await using var context = await _factory.CreateDbContextAsync();
        await using var transacao = await context.Database.BeginTransactionAsync();

        var pedido = await ObterPedidoParaAlteracaoAsync(context, item.IdPedido);
        if (pedido == null)
        {
            return ServiceResult.Fail("Pedido não encontrado.");
        }

        if (pedido.DataPedido.HasValue)
        {
            return ServiceResult.Fail("Não é possível alterar itens de um pedido fechado.");
        }

        var produto = await context.Produtos.FirstOrDefaultAsync(produto => produto.IdProduto == item.IdProduto);
        if (produto == null)
        {
            erros.AddError(nameof(item.IdProduto), "Produto não encontrado.");
            return ServiceResult.Fail("Revise os campos destacados.", erros.ToDictionary());
        }

        var atual = await context.ItensPedidos.FindAsync(item.IdPedido, item.IdProduto);

        if (atual == null)
        {
            context.ItensPedidos.Add(new ItemPedidoModel
            {
                IdPedido = item.IdPedido,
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

        try
        {
            await context.SaveChangesAsync();
            if (!await RecalcularTotalAsync(context, item.IdPedido))
            {
                return ServiceResult.Fail("Não é possível alterar itens de um pedido fechado.");
            }

            await transacao.CommitAsync();
            return ServiceResult.Ok(atual == null
                ? "Item adicionado ao pedido com sucesso."
                : "Item alterado com sucesso.");
        }
        catch (DbUpdateException ex) when (!EhFalhaNpgsql(ex))
        {
            return ServiceResult.Fail("Não foi possível salvar o item.");
        }
        catch (DbException ex) when (!EhFalhaNpgsql(ex))
        {
            return ServiceResult.Fail("Não foi possível salvar o item.");
        }
    }

    public async Task<ServiceResult> ExcluirAsync(int pedidoId, int produtoId)
    {
        await using var context = await _factory.CreateDbContextAsync();
        await using var transacao = await context.Database.BeginTransactionAsync();

        var pedido = await ObterPedidoParaAlteracaoAsync(context, pedidoId);
        if (pedido == null)
        {
            return ServiceResult.Fail("Pedido não encontrado.");
        }

        if (pedido.DataPedido.HasValue)
        {
            return ServiceResult.Fail("Não é possível excluir itens de um pedido fechado.");
        }

        var quantidadeItens = await context.ItensPedidos.CountAsync(item => item.IdPedido == pedidoId);
        if (quantidadeItens <= 1)
        {
            return ServiceResult.Fail("Não é possível remover o último item do pedido. Adicione pelo menos um item antes de remover este.");
        }

        var item = await context.ItensPedidos.FindAsync(pedidoId, produtoId);
        if (item == null)
        {
            return ServiceResult.Fail("Item não encontrado.");
        }

        context.ItensPedidos.Remove(item);

        try
        {
            await context.SaveChangesAsync();
            if (!await RecalcularTotalAsync(context, pedidoId))
            {
                return ServiceResult.Fail("Não é possível excluir itens de um pedido fechado.");
            }

            await transacao.CommitAsync();
            return ServiceResult.Ok("Item removido do pedido com sucesso.");
        }
        catch (DbUpdateException ex) when (!EhFalhaNpgsql(ex))
        {
            return ServiceResult.Fail("Não foi possível remover o item.");
        }
        catch (DbException ex) when (!EhFalhaNpgsql(ex))
        {
            return ServiceResult.Fail("Não foi possível remover o item.");
        }
    }

    private static async Task<PedidoModel> ObterPedidoParaAlteracaoAsync(PaperFlowContext context, int pedidoId)
    {
        var consulta = context.Database.IsNpgsql()
            ? context.Pedidos.FromSqlInterpolated($"SELECT * FROM \"Pedido\" WHERE \"IdPedido\" = {pedidoId} FOR UPDATE")
            : context.Pedidos.FromSqlInterpolated($"SELECT * FROM \"Pedido\" WHERE \"IdPedido\" = {pedidoId}");

        var pedidos = await consulta.AsNoTracking().ToListAsync();
        return pedidos.FirstOrDefault();
    }

    private static async Task<bool> RecalcularTotalAsync(PaperFlowContext context, int pedidoId)
    {
        var registros = await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE "Pedido"
            SET "ValorTotal" = COALESCE((
                SELECT SUM("Quantidade" * "ValorUnitario")
                FROM "ItemPedido"
                WHERE "IdPedido" = {pedidoId}), 0)
            WHERE "IdPedido" = {pedidoId} AND "DataPedido" IS NULL
            """);

        return registros > 0;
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
