using PaperFlow.Services.Enums;

namespace PaperFlow.Services;

public interface IDashboardService
{
    DashboardIntervalo ObterIntervalo(DashboardPeriodo periodo, DateTime? dataInicial = null, DateTime? dataFinal = null);
    Task<DashboardData> ObterAsync(DashboardPeriodo periodo, DateTime? dataInicial = null, DateTime? dataFinal = null);
}
