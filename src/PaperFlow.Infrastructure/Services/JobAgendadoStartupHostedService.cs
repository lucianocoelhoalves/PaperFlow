using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PaperFlow.Models;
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
        _logger.LogInformation("Reconciliação de jobs iniciada.");

        try
        {
            using var escopo = _escopo.CreateScope();
            var agendamentos = escopo.ServiceProvider.GetRequiredService<IJobSchedulerManutencao>();
            var execucoes = escopo.ServiceProvider.GetRequiredService<IJobExecucaoRecuperacao>();

            var reparo = await agendamentos.RepararAsync(cancellationToken);
            RegistrarResultado(reparo);

            if (reparo.ErrosConsultas.Count > 0)
            {
                throw new InvalidOperationException(
                    "Não foi possível realizar a reconciliação dos jobs agendados.");
            }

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

    private void RegistrarResultado(JobSchedulerReparo reparo)
    {
        const string contadores =
            "JobsAnalisados={JobsAnalisados}; JobsCriadosOuCorrigidos={JobsCriadosOuCorrigidos}; " +
            "TriggersCriadasOuCorrigidas={TriggersCriadasOuCorrigidas}; RecursosConsistentes={RecursosConsistentes}; " +
            "ItensPendentesPorExecucao={ItensPendentesPorExecucao}; FalhasPorItem={FalhasPorItem}; " +
            "RecursosOrfaosIdentificados={RecursosOrfaosIdentificados}; RecursosRemovidos={RecursosRemovidos}; " +
            "RecursosOrfaosPendentesPorExecucao={RecursosOrfaosPendentesPorExecucao}; " +
            "RecursosOrfaosPendentesDePreservacao={RecursosOrfaosPendentesDePreservacao}; " +
            "FalhasNaLimpeza={FalhasNaLimpeza}; ErrosConsultas={ErrosConsultas}";

        if (reparo.ErrosConsultas.Count > 0)
        {
            _logger.LogError(
                "Reconciliação de jobs interrompida por falha de consulta. " + contadores,
                reparo.JobsAnalisados,
                reparo.JobsCriadosOuCorrigidos,
                reparo.TriggersCriadasOuCorrigidas,
                reparo.RecursosConsistentes,
                reparo.ItensPendentesPorExecucao,
                reparo.FalhasPorItem,
                reparo.RecursosOrfaosIdentificados,
                reparo.RecursosRemovidos,
                reparo.RecursosOrfaosPendentesPorExecucao,
                reparo.RecursosOrfaosPendentesDePreservacao,
                reparo.FalhasNaLimpeza,
                string.Join(";", reparo.ErrosConsultas));
            return;
        }

        if (reparo.FalhasPorItem > 0 || reparo.FalhasNaLimpeza > 0)
        {
            _logger.LogError(
                "Reconciliação de jobs concluída com falhas individuais. " + contadores,
                reparo.JobsAnalisados,
                reparo.JobsCriadosOuCorrigidos,
                reparo.TriggersCriadasOuCorrigidas,
                reparo.RecursosConsistentes,
                reparo.ItensPendentesPorExecucao,
                reparo.FalhasPorItem,
                reparo.RecursosOrfaosIdentificados,
                reparo.RecursosRemovidos,
                reparo.RecursosOrfaosPendentesPorExecucao,
                reparo.RecursosOrfaosPendentesDePreservacao,
                reparo.FalhasNaLimpeza,
                string.Join(";", reparo.ErrosConsultas));
        }

        if (reparo.ItensPendentesPorExecucao > 0 ||
            reparo.RecursosOrfaosPendentesPorExecucao > 0 ||
            reparo.RecursosOrfaosPendentesDePreservacao > 0)
        {
            _logger.LogWarning(
                "Reconciliação de jobs concluída com pendências. " + contadores,
                reparo.JobsAnalisados,
                reparo.JobsCriadosOuCorrigidos,
                reparo.TriggersCriadasOuCorrigidas,
                reparo.RecursosConsistentes,
                reparo.ItensPendentesPorExecucao,
                reparo.FalhasPorItem,
                reparo.RecursosOrfaosIdentificados,
                reparo.RecursosRemovidos,
                reparo.RecursosOrfaosPendentesPorExecucao,
                reparo.RecursosOrfaosPendentesDePreservacao,
                reparo.FalhasNaLimpeza,
                string.Join(";", reparo.ErrosConsultas));
        }

        if (reparo.Sucesso)
        {
            _logger.LogInformation(
                "Reconciliação de jobs concluída integralmente. " + contadores,
                reparo.JobsAnalisados,
                reparo.JobsCriadosOuCorrigidos,
                reparo.TriggersCriadasOuCorrigidas,
                reparo.RecursosConsistentes,
                reparo.ItensPendentesPorExecucao,
                reparo.FalhasPorItem,
                reparo.RecursosOrfaosIdentificados,
                reparo.RecursosRemovidos,
                reparo.RecursosOrfaosPendentesPorExecucao,
                reparo.RecursosOrfaosPendentesDePreservacao,
                reparo.FalhasNaLimpeza,
                string.Join(";", reparo.ErrosConsultas));
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
