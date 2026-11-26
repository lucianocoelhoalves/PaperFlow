using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;
using Quartz;

namespace PaperFlow.Tests;

public class QuartzAdoJobStoreIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan TempoLimite = TimeSpan.FromSeconds(10);

    private PostgresTestDatabase _database = null!;

    private static async Task<T> AguardarAsync<T>(Task<T> tarefa, string operacao)
    {
        try
        {
            return await tarefa.WaitAsync(TempoLimite);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"Tempo limite excedido ao aguardar {operacao}.", ex);
        }
    }

    private static async Task AguardarAsync(Task tarefa, string operacao)
    {
        try
        {
            await tarefa.WaitAsync(TempoLimite);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"Tempo limite excedido ao aguardar {operacao}.", ex);
        }
    }

    private static async Task<T> AguardarAsync<T>(ValueTask<T> tarefa, string operacao)
    {
        try
        {
            return await tarefa.AsTask().WaitAsync(TempoLimite);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"Tempo limite excedido ao aguardar {operacao}.", ex);
        }
    }

    private static async Task AguardarAsync(ValueTask tarefa, string operacao)
    {
        try
        {
            await tarefa.AsTask().WaitAsync(TempoLimite);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"Tempo limite excedido ao aguardar {operacao}.", ex);
        }
    }

    public async Task InitializeAsync() => _database = await PostgresTestDatabase.CreateAsync();

    public Task DisposeAsync() =>
        AguardarAsync(_database.DisposeAsync().AsTask(), "descarte do banco PostgreSQL de teste");

    [Fact]
    public async Task AdoJobStore_DevePersistirJobETriggerAposReinicioDoScheduler()
    {
        var jobKey = new JobKey("integracao-job", "paperflow-it");
        var triggerKey = new TriggerKey("integracao-trigger", "paperflow-it");

        var nomeInstancia = $"PaperFlowIt-{Guid.NewGuid():N}";
        var factory = CriarFabrica(registrarJobProducao: false, nomeInstancia);
        IScheduler? scheduler = null;
        try
        {
            scheduler = await IniciarAsync(factory);
            var job = JobBuilder.Create<IntegracaoQuartzJob>()
                .WithIdentity(jobKey)
                .StoreDurably()
                .Build();
            var trigger = TriggerBuilder.Create()
                .WithIdentity(triggerKey)
                .ForJob(jobKey)
                .StartNow()
                .WithSimpleSchedule(schedule => schedule
                    .WithInterval(TimeSpan.FromHours(1))
                    .RepeatForever())
                .Build();

            await AguardarAsync(
                scheduler.ScheduleJob(job, trigger),
                "agendamento do job e trigger no AdoJobStore");

            Assert.Equal(
                1,
                await AguardarAsync(
                    ContarAsync("SELECT COUNT(*)::int FROM qrtz_job_details WHERE job_name = 'integracao-job'"),
                    "contagem de job_details"));
            Assert.Equal(
                1,
                await AguardarAsync(
                    ContarAsync("SELECT COUNT(*)::int FROM qrtz_triggers WHERE trigger_name = 'integracao-trigger'"),
                    "contagem de triggers"));

            Assert.Equal(
                0,
                await AguardarAsync(
                    ContarAsync("SELECT COUNT(*)::int FROM qrtz_scheduler_state"),
                    "contagem de scheduler_state"));
        }
        finally
        {
            if (scheduler != null)
            {
                await AguardarAsync(scheduler.Shutdown(), "encerramento do scheduler");
            }

            await AguardarAsync(factory.DisposeAsync().AsTask(), "descarte da fábrica do scheduler");
        }

        var factoryReiniciada = CriarFabrica(registrarJobProducao: false, nomeInstancia);
        IScheduler? schedulerReiniciado = null;
        try
        {
            schedulerReiniciado = await IniciarAsync(factoryReiniciada);

            Assert.NotNull(await AguardarAsync(
                schedulerReiniciado.GetJobDetail(jobKey),
                "leitura do job_detail após reinício"));
            Assert.NotNull(await AguardarAsync(
                schedulerReiniciado.GetTrigger(triggerKey),
                "leitura da trigger após reinício"));
        }
        finally
        {
            if (schedulerReiniciado != null)
            {
                await AguardarAsync(schedulerReiniciado.Shutdown(), "encerramento do scheduler reiniciado");
            }

            await AguardarAsync(factoryReiniciada.DisposeAsync().AsTask(), "descarte da fábrica reiniciada");
        }
    }

    [Fact]
    public async Task QuartzJobSchedulerService_ComAdoJobStore_DeveSincronizarJobAgendado()
    {
        var job = new JobAgendadoModel
        {
            Nome = "Job integração AdoJobStore",
            Email = "londripaper@example.com",
            Frequencia = JobAgendadoFrequencia.Diaria,
            HoraDiaria = new TimeSpan(8, 30, 0),
            DiasSemana = "12345",
            Ativo = true,
            EnviarSemMovimentacao = true
        };
        await _database.SeedAsync(job);

        var factory = CriarFabrica(
            registrarJobProducao: true,
            nomeInstancia: $"PaperFlowIt-{Guid.NewGuid():N}");
        IScheduler? scheduler = null;
        try
        {
            scheduler = await IniciarAsync(factory);
            using var serializacao = new JobSchedulerSerialization();
            var servico = new QuartzJobSchedulerService(
                scheduler,
                _database.Factory,
                serializacao,
                new TestLogger<QuartzJobSchedulerService>());

            await AguardarAsync(servico.SincronizarAsync(job), "sincronização do job no AdoJobStore");

            var agendamentos = await AguardarAsync(
                servico.ObterAgendamentosAsync(new[] { job.IdJobAgendado }),
                "obtenção de agendamentos no AdoJobStore");
            Assert.True(agendamentos.TryGetValue(job.IdJobAgendado, out var agendamento));
            Assert.True(agendamento.PossuiTrigger);
            Assert.Equal("Agendado", agendamento.Estado);
            Assert.NotNull(agendamento.ProximaExecucaoUtc);
            Assert.Equal(
                1,
                await AguardarAsync(
                    ContarAsync(
                        $"SELECT COUNT(*)::int FROM qrtz_job_details WHERE job_name = '{JobConstants.NomeJob(job.IdJobAgendado)}'"),
                    "contagem de job_details"));
        }
        finally
        {
            if (scheduler != null)
            {
                await AguardarAsync(scheduler.Shutdown(), "encerramento do scheduler");
            }

            await AguardarAsync(factory.DisposeAsync().AsTask(), "descarte da fábrica do scheduler");
        }
    }

    private StandaloneSchedulerFactory CriarFabrica(bool registrarJobProducao, string nomeInstancia) =>
        QuartzSchedulerBuilder.Create(quartz =>
        {
            quartz.ConfigureScheduler(options => options.InstanceName = nomeInstancia);
            quartz.UseDefaultThreadPool(1);
            quartz.UsePersistentStore(store =>
            {
                store.UsePostgres(_database.ConnectionString);
                store.ProvisionSchema();
            });

            if (registrarJobProducao)
            {
                quartz.Services.AddSingleton<IMovimentoPedidosWorkflowService, WorkflowMovimentoFalso>();
                quartz.AddJobType<MovimentoPedidosJob>();
            }
            else
            {
                quartz.AddJobType<IntegracaoQuartzJob>();
            }
        }).Build();

    private static async Task<IScheduler> IniciarAsync(StandaloneSchedulerFactory factory)
    {
        var scheduler = await AguardarAsync(factory.GetScheduler(), "obtenção do scheduler");
        await AguardarAsync(scheduler.Start(), "inicialização do scheduler");
        await AguardarAsync(scheduler.Standby(), "colocação do scheduler em standby");
        return scheduler;
    }

    private async Task<int> ContarAsync(string sql)
    {
        await using var conexao = new NpgsqlConnection(_database.ConnectionString);
        await AguardarAsync(conexao.OpenAsync(), "abertura de conexão PostgreSQL");
        await using var comando = new NpgsqlCommand(sql, conexao);
        return Convert.ToInt32(await AguardarAsync(
            comando.ExecuteScalarAsync(),
            "consulta de contagem no PostgreSQL"));
    }
}

internal sealed class IntegracaoQuartzJob : IJob
{
    public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken) =>
        ValueTask.CompletedTask;
}

internal sealed class WorkflowMovimentoFalso : IMovimentoPedidosWorkflowService
{
    public Task<MovimentoPedidosWorkflowResultado> ExecutarAsync(
        int idJobAgendado,
        DateTime dataReferencia,
        JobAgendadoOrigem origem,
        string jobTrigger,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(MovimentoPedidosWorkflowResultado.Sucesso());
}
