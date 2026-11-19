using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using PaperFlow.Models;

namespace PaperFlow.HealthChecks;

public sealed class DatabaseHealthCheck : IHealthCheck
{
    private readonly IDbContextFactory<PaperFlowContext> _contextFactory;

    public DatabaseHealthCheck(IDbContextFactory<PaperFlowContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));

        try
        {
            await using var dbContext = await _contextFactory.CreateDbContextAsync(timeout.Token);

            return await dbContext.Database.CanConnectAsync(timeout.Token)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy();
        }
        catch (Exception)
        {
            return HealthCheckResult.Unhealthy();
        }
    }
}
