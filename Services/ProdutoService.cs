using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Validators;

namespace PaperFlow.Services;

public interface IProdutoService
{
    Task<IReadOnlyList<ProdutoModel>> ListarAsync();
    Task<ProdutoModel> ObterAsync(int id);
    Task<IReadOnlyList<CategoriaModel>> ListarCategoriasAsync();
    Task<ServiceResult> SalvarAsync(ProdutoModel produto);
    Task<ServiceResult> ExcluirAsync(int id);
}

public sealed class ProdutoService : IProdutoService
{
    private readonly IDbContextFactory<PaperFlowContext> _factory;
    private readonly ProdutoValidator _validator;

    public ProdutoService(IDbContextFactory<PaperFlowContext> factory, ProdutoValidator validator)
    {
        _factory = factory;
        _validator = validator;
    }

    public async Task<IReadOnlyList<ProdutoModel>> ListarAsync()
    {
        await using var context = await _factory.CreateDbContextAsync();
        return await context.Produtos
            .AsNoTracking()
            .Include(produto => produto.Categoria)
            .OrderBy(produto => produto.Nome)
            .Select(produto => new ProdutoModel
            {
                IdProduto = produto.IdProduto,
                Nome = produto.Nome,
                IdCategoria = produto.IdCategoria,
                Categoria = produto.Categoria,
                PodeExcluir = !produto.ItensPedido.Any()
            })
            .ToListAsync();
    }

    public async Task<ProdutoModel> ObterAsync(int id)
    {
        await using var context = await _factory.CreateDbContextAsync();
        return await context.Produtos.AsNoTracking().FirstOrDefaultAsync(produto => produto.IdProduto == id);
    }

    public async Task<IReadOnlyList<CategoriaModel>> ListarCategoriasAsync()
    {
        await using var context = await _factory.CreateDbContextAsync();
        return await context.Categorias.AsNoTracking().OrderBy(categoria => categoria.Nome).ToListAsync();
    }

    public async Task<ServiceResult> SalvarAsync(ProdutoModel produto)
    {
        var erros = _validator.Validate(produto);
        if (erros.HasErrors)
        {
            return ServiceResult.Fail("Revise os campos destacados.", erros.ToDictionary());
        }

        await using var context = await _factory.CreateDbContextAsync();

        if (!await context.Categorias.AnyAsync(categoria => categoria.IdCategoria == produto.IdCategoria))
        {
            erros.AddError(nameof(produto.IdCategoria), "A categoria selecionada não existe.");
            return ServiceResult.Fail("Revise os campos destacados.", erros.ToDictionary());
        }

        try
        {
            produto.Nome = produto.Nome.Trim();

            if (produto.IdProduto > 0)
            {
                var atual = await context.Produtos.FindAsync(produto.IdProduto);
                if (atual == null)
                {
                    return ServiceResult.Fail("Produto não encontrado.");
                }

                atual.Nome = produto.Nome;
                atual.IdCategoria = produto.IdCategoria;
            }
            else
            {
                context.Produtos.Add(new ProdutoModel
                {
                    Nome = produto.Nome,
                    IdCategoria = produto.IdCategoria
                });
            }

            await context.SaveChangesAsync();
            return ServiceResult.Ok(produto.IdProduto > 0
                ? "Produto alterado com sucesso."
                : "Produto cadastrado com sucesso.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail("Não foi possível salvar o produto.");
        }
    }

    public async Task<ServiceResult> ExcluirAsync(int id)
    {
        await using var context = await _factory.CreateDbContextAsync();
        var produto = await context.Produtos
            .Include(item => item.ItensPedido)
            .FirstOrDefaultAsync(item => item.IdProduto == id);

        if (produto == null)
        {
            return ServiceResult.Fail("Produto não encontrado.");
        }

        if (produto.ItensPedido.Any())
        {
            return ServiceResult.Fail("Não é possível excluir o produto: existem pedidos vinculados.");
        }

        try
        {
            context.Produtos.Remove(produto);
            await context.SaveChangesAsync();
            return ServiceResult.Ok("Produto excluído com sucesso.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail("Não foi possível excluir o produto.");
        }
    }
}
