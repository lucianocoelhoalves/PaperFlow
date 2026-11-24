using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PaperFlow.Observability;

namespace PaperFlow.Services;

public sealed class JobAgendadoStartupHostedService : IHostedService
{
    private readonly IServiceScopeFactory _escopo;
    private readonly ILogger<JobAgendadoStartupHostedService> _logger;

    public JobAgendadoStartupHostedService(
        IServiceScopeFactory escopo,
        ILogger<JobAgendadoStartupHostedService> logger)
    {
        _escopo = escopo;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Sincronização de jobs iniciada.");

        try
        {
            using var escopo = _escopo.CreateScope();
            var agendamentos = escopo.ServiceProvider.GetRequiredService<IJobSchedulerService>();
            var execucoes = escopo.ServiceProvider.GetRequiredService<IJobExecucaoService>();

            await agendamentos.SincronizarTodosAsync();
            _logger.LogInformation("Sincronização de jobs concluída.");

            await execucoes.RecuperarExecucoesInterrompidasAsync();
            _logger.LogInformation("Recuperação de execuções interrompidas concluída.");
        }
        catch (Exception ex)
        {
            var campos = ExceptionLogging.ObterCampos(ex);
            _logger.LogError(
                "Falha durante a inicialização dos jobs agendados. ExceptionType={ExceptionType}; DatabaseExceptionType={DatabaseExceptionType}; SqlState={SqlState}",
                campos.ExceptionType,
                campos.DatabaseExceptionType,
                campos.SqlState);
            throw;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
