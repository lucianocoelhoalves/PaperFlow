using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using PaperFlow.HealthChecks;
using PaperFlow.Models;

namespace PaperFlow.Tests;

public class DatabaseHealthCheckTests
{
    [Fact]
    public async Task CheckHealthAsync_ComBancoDisponivel_DeveRetornarHealthy()
    {
        await using var database = new SqliteTestDatabase();
        var healthCheck = new DatabaseHealthCheck(database.Factory);

        var result = await healthCheck.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task CheckHealthAsync_ComFalhaNaConexao_DeveRetornarUnhealthy()
    {
        var healthCheck = new DatabaseHealthCheck(new ThrowingDbContextFactory());

        var result = await healthCheck.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
    }

    private sealed class ThrowingDbContextFactory : IDbContextFactory<PaperFlowContext>
    {
        public PaperFlowContext CreateDbContext() => throw new InvalidOperationException();

        public Task<PaperFlowContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromException<PaperFlowContext>(new InvalidOperationException());
    }
}
