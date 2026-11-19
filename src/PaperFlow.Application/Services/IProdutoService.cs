using PaperFlow.Models;

namespace PaperFlow.Services;

public interface IProdutoService
{
    Task<IReadOnlyList<ProdutoModel>> ListarAsync();
    Task<ProdutoModel> ObterAsync(int id);
    Task<IReadOnlyList<CategoriaModel>> ListarCategoriasAsync();
    Task<ServiceResult> SalvarAsync(ProdutoModel produto);
    Task<ServiceResult> ExcluirAsync(int id);
}
