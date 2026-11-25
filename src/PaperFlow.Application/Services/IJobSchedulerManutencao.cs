using PaperFlow.Models;

namespace PaperFlow.Services;

public interface IJobSchedulerManutencao
{
    Task<JobSchedulerDiagnostico> DiagnosticarAsync(CancellationToken cancellationToken = default);
    Task<JobSchedulerReparo> RepararAsync(CancellationToken cancellationToken = default);
}
