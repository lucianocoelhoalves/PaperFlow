using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace PaperFlow.Services;

public sealed class JobAgendadoStartupHostedService : IHostedService
{
    private readonly IServiceScopeFactory _escopo;

    public JobAgendadoStartupHostedService(IServiceScopeFactory escopo) => _escopo = escopo;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var escopo = _escopo.CreateScope();
        var agendamentos = escopo.ServiceProvider.GetRequiredService<IJobSchedulerService>();
        var execucoes = escopo.ServiceProvider.GetRequiredService<IJobExecucaoService>();

        await agendamentos.SincronizarTodosAsync();
        await execucoes.RecuperarExecucoesInterrompidasAsync();
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
