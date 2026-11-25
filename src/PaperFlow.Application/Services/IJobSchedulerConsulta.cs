using PaperFlow.Models;

namespace PaperFlow.Services;

public interface IJobSchedulerConsulta
{
    Task<IReadOnlyDictionary<int, JobAgendamentoInfo>> ObterAgendamentosAsync(IReadOnlyList<int> ids);
}
