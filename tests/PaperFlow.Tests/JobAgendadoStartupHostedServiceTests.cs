using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;
using Xunit;

namespace PaperFlow.Tests;

public class JobAgendadoStartupHostedServiceTests
{
    [Fact]
    public async Task StartAsync_DeveSincronizarERecuperarComLogsInformativos()
    {
        var scheduler = new SchedulerFalso();
        var execucoes = new ExecucoesFalso();
        var logger = new TestLogger<JobAgendadoStartupHostedService>();
        var (service, provider) = CriarServico(scheduler, execucoes, logger);

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);
        }

        Assert.Equal(1, scheduler.Sincronizacoes);
        Assert.Equal(1, execucoes.Recuperacoes);
        Assert.Equal(3, logger.Entries.Count);
        Assert.All(logger.Entries, entry => Assert.Equal(LogLevel.Information, entry.Level));
        Assert.Contains("Sincronização de jobs iniciada.", logger.Entries.Select(entry => entry.Message));
        Assert.Contains("Sincronização de jobs concluída.", logger.Entries.Select(entry => entry.Message));
        Assert.Contains("Recuperação de execuções interrompidas concluída.", logger.Entries.Select(entry => entry.Message));
    }

    [Fact]
    public async Task StartAsync_QuandoFalha_DeveRegistrarLogSeguroEPropagar()
    {
        var falha = new InvalidOperationException(
            "segredo",
            new PostgresException("detalhe-secreto", "ERROR", "ERROR", "23505"));
        var scheduler = new SchedulerFalso { Falha = falha };
        var execucoes = new ExecucoesFalso();
        var logger = new TestLogger<JobAgendadoStartupHostedService>();
        var (service, provider) = CriarServico(scheduler, execucoes, logger);

        InvalidOperationException lancada;
        using (provider)
        {
            lancada = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.StartAsync(CancellationToken.None));
        }

        Assert.Same(falha, lancada);
        Assert.Equal(0, execucoes.Recuperacoes);
        Assert.Contains("Sincronização de jobs iniciada.", logger.Entries.Select(item => item.Message));
        var entry = Assert.Single(logger.Entries, item => item.Level == LogLevel.Error);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Null(entry.Exception);
        Assert.Equal("System.InvalidOperationException", entry.Values["ExceptionType"]);
        Assert.Equal("Npgsql.PostgresException", entry.Values["DatabaseExceptionType"]);
        Assert.Equal("23505", entry.Values["SqlState"]);
        Assert.StartsWith("Falha durante a inicialização dos jobs agendados.", entry.Message);
        Assert.DoesNotContain("segredo", entry.Message);
        Assert.DoesNotContain("detalhe-secreto", entry.Message);
        Assert.DoesNotContain("segredo", entry.Values.Values.OfType<string>());
        Assert.DoesNotContain("detalhe-secreto", entry.Values.Values.OfType<string>());
        Assert.DoesNotContain("concluída", logger.Entries.Select(item => item.Message));
    }

    private static (JobAgendadoStartupHostedService Servico, ServiceProvider Provider) CriarServico(
        IJobSchedulerService scheduler,
        IJobExecucaoService execucoes,
        TestLogger<JobAgendadoStartupHostedService> logger)
    {
        var servicos = new ServiceCollection();
        servicos.AddSingleton(scheduler);
        servicos.AddSingleton(execucoes);
        var provider = servicos.BuildServiceProvider();

        var servico = new JobAgendadoStartupHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            logger);

        return (servico, provider);
    }

    private sealed class SchedulerFalso : IJobSchedulerService
    {
        public int Sincronizacoes { get; private set; }

        public Exception? Falha { get; init; }

        public Task SincronizarTodosAsync()
        {
            if (Falha is not null)
            {
                return Task.FromException(Falha);
            }

            Sincronizacoes++;
            return Task.CompletedTask;
        }

        public Task SincronizarAsync(JobAgendadoModel job) => Task.CompletedTask;

        public Task RemoverAsync(int idJobAgendado) => Task.CompletedTask;

        public Task DispararAgoraAsync(int idJobAgendado) => Task.CompletedTask;

        public Task<IReadOnlyDictionary<int, JobAgendamentoInfo>> ObterAgendamentosAsync(IReadOnlyList<int> ids) =>
            Task.FromResult<IReadOnlyDictionary<int, JobAgendamentoInfo>>(new Dictionary<int, JobAgendamentoInfo>());

        public Task<JobSchedulerDiagnostico> DiagnosticarAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new JobSchedulerDiagnostico());

        public Task<JobSchedulerReparo> RepararAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new JobSchedulerReparo());
    }

    private sealed class ExecucoesFalso : IJobExecucaoService
    {
        public int Recuperacoes { get; private set; }

        public Task<ServiceResult<JobExecucaoModel>> IniciarAsync(
            int idJobAgendado,
            DateTime dataReferencia,
            JobAgendadoOrigem origem,
            string jobTrigger) =>
            Task.FromException<ServiceResult<JobExecucaoModel>>(new NotSupportedException());

        public Task<ServiceResult> ConcluirAsync(int idJobExecucao, JobExecucaoConclusao conclusao) =>
            Task.FromException<ServiceResult>(new NotSupportedException());

        public Task<ServiceResult> FalharAsync(int idJobExecucao, string motivo) =>
            Task.FromException<ServiceResult>(new NotSupportedException());

        public Task<ServiceResult> RegistrarEmailAsync(
            int idJobExecucao,
            string destinatario,
            string assunto,
            JobEmailStatus status,
            string erro) =>
            Task.FromException<ServiceResult>(new NotSupportedException());

        public Task<IReadOnlyList<JobExecucaoModel>> ListarAsync(int idJobAgendado) =>
            Task.FromResult<IReadOnlyList<JobExecucaoModel>>(Array.Empty<JobExecucaoModel>());

        public Task RecuperarExecucoesInterrompidasAsync()
        {
            Recuperacoes++;
            return Task.CompletedTask;
        }
    }
}
