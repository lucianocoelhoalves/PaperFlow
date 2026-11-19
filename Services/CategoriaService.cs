using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Validators;

namespace PaperFlow.Services;

public interface ICategoriaService
{
    Task<IReadOnlyList<CategoriaModel>> ListarAsync();
    Task<CategoriaModel> ObterAsync(int id);
    Task<ServiceResult> SalvarAsync(CategoriaModel categoria);
    Task<ServiceResult> ExcluirAsync(int id);
}

public sealed class CategoriaService : ICategoriaService
{
    private readonly IDbContextFactory<PaperFlowContext> _factory;
    private readonly CategoriaValidator _validator;

    public CategoriaService(IDbContextFactory<PaperFlowContext> factory, CategoriaValidator validator)
    {
        _factory = factory;
        _validator = validator;
    }

    public async Task<IReadOnlyList<CategoriaModel>> ListarAsync()
    {
        await using var context = await _factory.CreateDbContextAsync();
        return await context.Categorias
            .AsNoTracking()
            .OrderBy(categoria => categoria.Nome)
            .Select(categoria => new CategoriaModel
            {
                IdCategoria = categoria.IdCategoria,
                Nome = categoria.Nome,
                PodeExcluir = !categoria.Produtos.Any()
            })
            .ToListAsync();
    }

    public async Task<CategoriaModel> ObterAsync(int id)
    {
        await using var context = await _factory.CreateDbContextAsync();
        return await context.Categorias.AsNoTracking().FirstOrDefaultAsync(categoria => categoria.IdCategoria == id);
    }

    public async Task<ServiceResult> SalvarAsync(CategoriaModel categoria)
    {
        var erros = _validator.Validate(categoria);
        if (erros.HasErrors)
        {
            return ServiceResult.Fail("Revise os campos destacados.", erros.ToDictionary());
        }

        await using var context = await _factory.CreateDbContextAsync();
        var nome = categoria.Nome.Trim();

        var duplicada = await context.Categorias.AnyAsync(item =>
            item.IdCategoria != categoria.IdCategoria && item.Nome.ToLower() == nome.ToLower());

        if (duplicada)
        {
            erros.AddError(nameof(categoria.Nome), "Já existe uma categoria com este nome.");
            return ServiceResult.Fail("Revise os campos destacados.", erros.ToDictionary());
        }

        try
        {
            if (categoria.IdCategoria > 0)
            {
                var atual = await context.Categorias.FindAsync(categoria.IdCategoria);
                if (atual == null)
                {
                    return ServiceResult.Fail("Categoria não encontrada.");
                }

                atual.Nome = nome;
            }
            else
            {
                context.Categorias.Add(new CategoriaModel { Nome = nome });
            }

            await context.SaveChangesAsync();
            return ServiceResult.Ok(categoria.IdCategoria > 0
                ? "Categoria alterada com sucesso."
                : "Categoria cadastrada com sucesso.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail("Não foi possível salvar a categoria.");
        }
    }

    public async Task<ServiceResult> ExcluirAsync(int id)
    {
        await using var context = await _factory.CreateDbContextAsync();
        var categoria = await context.Categorias
            .Include(item => item.Produtos)
            .FirstOrDefaultAsync(item => item.IdCategoria == id);

        if (categoria == null)
        {
            return ServiceResult.Fail("Categoria não encontrada.");
        }

        if (categoria.Produtos.Any())
        {
            return ServiceResult.Fail("Não é possível excluir a categoria: existem produtos vinculados.");
        }

        try
        {
            context.Categorias.Remove(categoria);
            await context.SaveChangesAsync();
            return ServiceResult.Ok("Categoria excluída com sucesso.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail("Não foi possível excluir a categoria.");
        }
    }
}
