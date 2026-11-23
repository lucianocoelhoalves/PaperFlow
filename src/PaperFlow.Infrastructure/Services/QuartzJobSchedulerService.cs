using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Services.Enums;
using Quartz;

namespace PaperFlow.Services;

public sealed class QuartzJobSchedulerService : IJobSchedulerService
{
    private readonly IScheduler _scheduler;
    private readonly IDbContextFactory<PaperFlowContext> _factory;

    public QuartzJobSchedulerService(IScheduler scheduler, IDbContextFactory<PaperFlowContext> factory)
    {
        _scheduler = scheduler;
        _factory = factory;
    }

    public async Task SincronizarTodosAsync()
    {
        await using var context = await _factory.CreateDbContextAsync();
        var jobs = await context.JobsAgendados.AsNoTracking().ToListAsync();
        var ids = jobs.Select(job => job.IdJobAgendado).ToHashSet();

        foreach (var job in jobs)
        {
            await SincronizarAsync(job);
        }

        var trigges = await _scheduler.GetTriggerKeys(GroupMatcher<TriggerKey>.GroupEquals(JobConstants.TriggerGroup));
        foreach (var trigger in trigges.Where(item => !ids.Contains(ParseJobId(item.Name))))
        {
            await _scheduler.UnscheduleJob(trigger);
        }
    }

    public async Task SincronizarAsync(JobAgendadoModel job)
    {
        var jobKey = CriarJobKey(job.IdJobAgendado);
        var triggerKey = CriarTriggerKey(job.IdJobAgendado);
        var jobDetail = JobBuilder.Create<MovimentoPedidosJob>()
            .WithIdentity(jobKey)
            .DisallowConcurrentExecution()
            .UsingJobData(JobConstants.IdJobAgendadoKey, job.IdJobAgendado)
            .Build();

        var trigger = CriarTrigger(job, jobKey, triggerKey);
        await _scheduler.ScheduleJob(jobDetail, trigger, new ScheduleJobOptions
        {
            Replace = true,
            Paused = !job.Ativo
        });

        if (job.Ativo)
        {
            await _scheduler.ResumeTrigger(triggerKey);
        }
    }

    public async Task RemoverAsync(int idJobAgendado)
    {
        var triggerKey = CriarTriggerKey(idJobAgendado);
        await _scheduler.UnscheduleJob(triggerKey);
        await _scheduler.DeleteJob(CriarJobKey(idJobAgendado));
    }

    public async Task DispararAgoraAsync(int idJobAgendado)
    {
        await using var context = await _factory.CreateDbContextAsync();
        var job = await context.JobsAgendados.AsNoTracking()
            .FirstOrDefaultAsync(item => item.IdJobAgendado == idJobAgendado);

        if (job == null)
        {
            throw new InvalidOperationException("Job agendado não encontrado.");
        }

        if (await _scheduler.GetJobDetail(CriarJobKey(idJobAgendado)) == null)
        {
            await SincronizarAsync(job);
        }

        var dados = new JobDataMap
        {
            [JobConstants.IdJobAgendadoKey] = idJobAgendado,
            [JobConstants.OrigemKey] = JobAgendadoOrigem.Manual.ToString()
        };

        await _scheduler.TriggerJob(CriarJobKey(idJobAgendado), dados);
    }

    public async Task<IReadOnlyDictionary<int, JobAgendamentoInfo>> ObterAgendamentosAsync(IReadOnlyList<int> ids)
    {
        var resultado = new Dictionary<int, JobAgendamentoInfo>();

        foreach (var id in ids.Distinct())
        {
            var triggerKey = CriarTriggerKey(id);
            var trigger = await _scheduler.GetTrigger(triggerKey);
            if (trigger == null)
            {
                continue;
            }

            var estado = await _scheduler.GetTriggerState(triggerKey);
            resultado[id] = new JobAgendamentoInfo
            {
                IdJobAgendado = id,
                ProximaExecucaoUtc = trigger.NextFireTimeUtc,
                UltimaExecucaoUtc = trigger.PreviousFireTimeUtc,
                PossuiTrigger = true,
                Estado = estado switch
                {
                    TriggerState.Normal => "Agendado",
                    TriggerState.Paused => "Pausado",
                    TriggerState.Executing => "Em execução",
                    TriggerState.Blocked => "Em execução",
                    TriggerState.Awaiting => "Aguardando",
                    _ => estado.ToString()
                }
            };
        }

        return resultado;
    }

    private static ITrigger CriarTrigger(
        JobAgendadoModel job,
        JobKey jobKey,
        TriggerKey triggerKey)
    {
        var agora = new DateTimeOffset(DateTime.SpecifyKind(PaperFlowTime.Now, DateTimeKind.Local));
        var builder = TriggerBuilder.Create()
            .WithIdentity(triggerKey)
            .ForJob(jobKey)
            .UsingJobData(JobConstants.IdJobAgendadoKey, job.IdJobAgendado)
            .UsingJobData(JobConstants.OrigemKey, JobAgendadoOrigem.Agendado.ToString())
            .StartAt(job.Frequencia == JobAgendadoFrequencia.Intervalo
                ? agora.AddMinutes(job.IntervaloMinutos ?? 5)
                : agora);

        if (job.Frequencia == JobAgendadoFrequencia.Diaria)
        {
            var hora = new TimeOnly(job.HoraDiaria.Hours, job.HoraDiaria.Minutes, job.HoraDiaria.Seconds);
            return builder.WithSchedule(DailyTimeIntervalScheduleBuilder.Create()
                .OnEveryDay()
                .StartingDailyAt(hora)
                .WithInterval(1, IntervalUnit.Day)
                .WithMisfireInstruction(DailyTimeIntervalTriggerMisfireInstruction.DoNothing))
                .Build();
        }

        return builder.WithSchedule(SimpleScheduleBuilder.Create()
            .WithInterval(TimeSpan.FromMinutes(job.IntervaloMinutos ?? 5))
            .RepeatForever()
            .WithMisfireInstruction(SimpleTriggerMisfireInstruction.NextWithExistingCount))
            .Build();
    }

    private static JobKey CriarJobKey(int idJobAgendado) =>
        new(JobConstants.NomeJob(idJobAgendado), JobConstants.JobGroup);

    private static TriggerKey CriarTriggerKey(int idJobAgendado) =>
        new(JobConstants.NomeJob(idJobAgendado), JobConstants.TriggerGroup);

    private static int ParseJobId(string nome)
    {
        var prefixo = JobConstants.JobNamePrefix;
        return nome.StartsWith(prefixo, StringComparison.Ordinal) && int.TryParse(nome[prefixo.Length..], out var id)
            ? id
            : -1;
    }
}
