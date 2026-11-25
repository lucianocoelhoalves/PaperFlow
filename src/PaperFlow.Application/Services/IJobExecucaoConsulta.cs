using PaperFlow.Models;

namespace PaperFlow.Services;

public interface IJobExecucaoConsulta
{
    Task<IReadOnlyList<JobExecucaoModel>> ListarAsync(int jobAgendadoId);
}
