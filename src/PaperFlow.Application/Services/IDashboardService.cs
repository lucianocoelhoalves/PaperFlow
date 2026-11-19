namespace PaperFlow.Services;

public interface IDashboardService
{
    DashboardIntervalo ObterIntervalo(DashboardPeriodo periodo);
    Task<DashboardData> ObterAsync(DashboardPeriodo periodo);
}
