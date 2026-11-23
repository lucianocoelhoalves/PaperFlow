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
        var triggerKey = CriarTriggerKey(job.IdJobAgendado);
        var trigger = CriarTrigger(job, CriarJobKey(job.IdJobAgendado), triggerKey);

        await _scheduler.ScheduleJob(CriarJobDetail(job.IdJobAgendado), trigger, new ScheduleJobOptions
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

        var jobKey = CriarJobKey(idJobAgendado);
        if (await _scheduler.GetJobDetail(jobKey) == null)
        {
            await _scheduler.AddJob(CriarJobDetail(idJobAgendado), new AddJobOptions
            {
                StoreNonDurableWhileAwaitingScheduling = true
            });
        }

        var trigger = TriggerBuilder.Create()
            .WithIdentity(CriarTriggerKeyManual(idJobAgendado))
            .ForJob(jobKey)
            .UsingJobData(JobConstants.IdJobAgendadoKey, idJobAgendado)
            .UsingJobData(JobConstants.OrigemKey, JobAgendadoOrigem.Manual.ToString())
            .StartNow()
            .Build();

        await _scheduler.ScheduleJob(trigger, new ScheduleJobOptions());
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

    private static IJobDetail CriarJobDetail(int idJobAgendado) =>
        JobBuilder.Create<MovimentoPedidosJob>()
            .WithIdentity(CriarJobKey(idJobAgendado))
            .DisallowConcurrentExecution()
            .UsingJobData(JobConstants.IdJobAgendadoKey, idJobAgendado)
            .Build();

    private static ITrigger CriarTrigger(
        JobAgendadoModel job,
        JobKey jobKey,
        TriggerKey triggerKey)
    {
        var agora = new DateTimeOffset(DateTime.SpecifyKind(PaperFlowTime.Now, DateTimeKind.Local));
        var inicio = job.Frequencia switch
        {
            JobAgendadoFrequencia.Intervalo => agora.AddMinutes(job.IntervaloMinutos ?? 5),
            JobAgendadoFrequencia.Diaria => ProximoHorarioDiario(agora, job.HoraDiaria),
            _ => agora
        };

        var builder = TriggerBuilder.Create()
            .WithIdentity(triggerKey)
            .ForJob(jobKey)
            .UsingJobData(JobConstants.IdJobAgendadoKey, job.IdJobAgendado)
            .UsingJobData(JobConstants.OrigemKey, JobAgendadoOrigem.Agendado.ToString())
            .StartAt(inicio);

        if (job.Frequencia == JobAgendadoFrequencia.Diaria)
        {
            return builder.WithSchedule(CalendarIntervalScheduleBuilder.Create()
                    .WithInterval(1, IntervalUnit.Day)
                    .WithMisfireInstruction(CalendarIntervalTriggerMisfireInstruction.DoNothing))
                .Build();
        }

        if (job.Frequencia == JobAgendadoFrequencia.Semanal)
        {
            var expressao = CronExpressionBuilder.Create()
                .AtTime(new TimeOnly(job.HoraDiaria.Hours, job.HoraDiaria.Minutes))
                .WithDaysOfWeek(job.ObterDiasSemana().ToArray())
                .Build();

            return builder.WithSchedule(CronScheduleBuilder.Create(expressao)
                    .InTimeZone(TimeZoneInfo.FindSystemTimeZoneById(JobConstants.FusoHorario))
                    .WithMisfireInstruction(CronTriggerMisfireInstruction.DoNothing))
                .Build();
        }

        return builder.WithSchedule(SimpleScheduleBuilder.Create()
            .WithInterval(TimeSpan.FromMinutes(job.IntervaloMinutos ?? 5))
            .RepeatForever()
            .WithMisfireInstruction(SimpleTriggerMisfireInstruction.NextWithExistingCount))
            .Build();
    }

    private static DateTimeOffset ProximoHorarioDiario(DateTimeOffset agora, TimeSpan hora)
    {
        var candidato = new DateTimeOffset(
            agora.Year, agora.Month, agora.Day,
            hora.Hours, hora.Minutes, hora.Seconds,
            agora.Offset);

        return candidato > agora ? candidato : candidato.AddDays(1);
    }

    private static JobKey CriarJobKey(int idJobAgendado) =>
        new(JobConstants.NomeJob(idJobAgendado), JobConstants.JobGroup);

    private static TriggerKey CriarTriggerKey(int idJobAgendado) =>
        new(JobConstants.NomeJob(idJobAgendado), JobConstants.TriggerGroup);

    private static TriggerKey CriarTriggerKeyManual(int idJobAgendado) =>
        new($"{JobConstants.NomeJob(idJobAgendado)}-manual-{Guid.NewGuid():N}", JobConstants.ManualTriggerGroup);

    private static int ParseJobId(string nome)
    {
        var prefixo = JobConstants.JobNamePrefix;
        return nome.StartsWith(prefixo, StringComparison.Ordinal) && int.TryParse(nome[prefixo.Length..], out var id)
            ? id
            : -1;
    }
}
