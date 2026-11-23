using PaperFlow.Models;
using PaperFlow.Services.Enums;

namespace PaperFlow.Services;

public interface IJobAgendadoService
{
    Task<IReadOnlyList<JobAgendadoModel>> ListarAsync();
    Task<IReadOnlyDictionary<int, string>> ObterEstadosAsync();
    Task<JobAgendadoModel> ObterAsync(int id);
    Task<ServiceResult<JobAgendadoModel>> SalvarAsync(JobAgendadoModel job, bool inclusao);
    Task<ServiceResult> ExcluirAsync(int id);
    Task<ServiceResult> AlternarAtivoAsync(int id, bool ativo);
    Task<JobPainelModel> ObterPainelAsync();
}
