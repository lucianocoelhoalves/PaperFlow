using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Validators;

namespace PaperFlow.Services;

public interface IItemPedidoService
{
    Task<IReadOnlyList<ItemPedidoModel>> ListarAsync(int pedidoId);
    Task<ItemPedidoModel> ObterAsync(int pedidoId, int produtoId);
    Task<IReadOnlyList<ProdutoModel>> ListarProdutosAsync();
    Task<ServiceResult> SalvarAsync(ItemPedidoModel item);
    Task<ServiceResult> ExcluirAsync(int pedidoId, int produtoId);
}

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

    public async Task<ServiceResult> SalvarAsync(ItemPedidoModel item)
    {
        var erros = _validator.Validate(item);
        if (erros.HasErrors)
        {
            return ServiceResult.Fail("Revise os campos destacados.", erros.ToDictionary());
        }

        await using var context = await _factory.CreateDbContextAsync();
        await using var transacao = await context.Database.BeginTransactionAsync();

        var pedido = await context.Pedidos.FirstOrDefaultAsync(pedido => pedido.IdPedido == item.IdPedido);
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
            await RecalcularTotalAsync(context, item.IdPedido);
            await context.SaveChangesAsync();
            await transacao.CommitAsync();
            return ServiceResult.Ok(atual == null
                ? "Item adicionado ao pedido com sucesso."
                : "Item alterado com sucesso.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail("Não foi possível salvar o item.");
        }
    }

    public async Task<ServiceResult> ExcluirAsync(int pedidoId, int produtoId)
    {
        await using var context = await _factory.CreateDbContextAsync();
        await using var transacao = await context.Database.BeginTransactionAsync();

        var pedido = await context.Pedidos.FirstOrDefaultAsync(pedido => pedido.IdPedido == pedidoId);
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
            await RecalcularTotalAsync(context, pedidoId);
            await context.SaveChangesAsync();
            await transacao.CommitAsync();
            return ServiceResult.Ok("Item removido do pedido com sucesso.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail("Não foi possível remover o item.");
        }
    }

    private static async Task RecalcularTotalAsync(PaperFlowContext context, int pedidoId)
    {
        var pedido = await context.Pedidos.FindAsync(pedidoId);
        if (pedido == null)
        {
            return;
        }

        var itens = await context.ItensPedidos
            .Where(item => item.IdPedido == pedidoId)
            .Select(item => new { item.Quantidade, item.ValorUnitario })
            .ToListAsync();

        pedido.ValorTotal = itens.Sum(item => item.Quantidade * item.ValorUnitario);
    }
}
