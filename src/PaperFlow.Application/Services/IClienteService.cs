using PaperFlow.Models;

namespace PaperFlow.Services;

public interface IClienteService
{
    Task<IReadOnlyList<ClienteModel>> ListarAsync();
    Task<ClienteModel> ObterAsync(int id);
    Task<ServiceResult> SalvarAsync(ClienteModel cliente, bool inclusao);
    Task<ServiceResult> ExcluirAsync(int id);
}
