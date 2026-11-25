using PaperFlow.Models;

namespace PaperFlow.Services;

public interface IJobAgendadoConsulta
{
    Task<JobAgendadoModel> ObterAsync(int id);
}
