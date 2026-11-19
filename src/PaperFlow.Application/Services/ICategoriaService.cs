using PaperFlow.Models;

namespace PaperFlow.Services;

public interface ICategoriaService
{
    Task<IReadOnlyList<CategoriaModel>> ListarAsync();
    Task<CategoriaModel> ObterAsync(int id);
    Task<ServiceResult> SalvarAsync(CategoriaModel categoria);
    Task<ServiceResult> ExcluirAsync(int id);
}
