using PaperFlow.Models;

namespace PaperFlow.Services;

public interface IJobSchedulerService
{
    Task SincronizarTodosAsync();
    Task SincronizarAsync(JobAgendadoModel job);
    Task RemoverAsync(int idJobAgendado);
    Task DispararAgoraAsync(int idJobAgendado);
    Task<IReadOnlyDictionary<int, JobAgendamentoInfo>> ObterAgendamentosAsync(IReadOnlyList<int> ids);
    Task<JobSchedulerDiagnostico> DiagnosticarAsync(CancellationToken cancellationToken = default);
    Task<JobSchedulerReparo> RepararAsync(CancellationToken cancellationToken = default);
}

public interface IJobSchedulerOperacoesInternas
{
    Task SincronizarAsync(JobAgendadoModel job);
    Task RemoverAsync(int idJobAgendado);
}
