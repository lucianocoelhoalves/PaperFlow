using System.Collections.Specialized;
using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;
using Quartz;

namespace PaperFlow.Tests;

public class QuartzJobSchedulerServiceTests : IAsyncLifetime
{
    private SqliteTestDatabase _database = null!;
    private IScheduler _scheduler = null!;
    private QuartzJobSchedulerService _service = null!;

    public async Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        var properties = new NameValueCollection
        {
            ["quartz.scheduler.instanceName"] = $"PaperFlowTests-{Guid.NewGuid():N}",
            ["quartz.threadPool.type"] = "Quartz.Simpl.SimpleThreadPool, Quartz",
            ["quartz.threadPool.threadCount"] = "1",
            ["quartz.jobStore.type"] = "Quartz.Simpl.RAMJobStore, Quartz"
        };

        _scheduler = await QuartzSchedulerBuilder.Create()
            .UseProperties(properties)
            .BuildScheduler();
        await _scheduler.Standby();
        _service = new QuartzJobSchedulerService(_scheduler, _database.Factory);
    }

    public async Task DisposeAsync()
    {
        await _scheduler.Shutdown(false);
        await _database.DisposeAsync();
    }

    private async Task<JobAgendadoModel> CriarJobAsync(
        JobAgendadoFrequencia frequencia = JobAgendadoFrequencia.Diaria,
        string diasSemana = "12345",
        TimeSpan? horaDiaria = null)
    {
        var job = new JobAgendadoModel
        {
            Nome = $"Job {Guid.NewGuid():N}",
            Email = "londripaper@example.com",
            Frequencia = frequencia,
            HoraDiaria = horaDiaria ?? new TimeSpan(8, 30, 0),
            DiasSemana = diasSemana,
            IntervaloMinutos = frequencia == JobAgendadoFrequencia.Intervalo ? 15 : null,
            Ativo = true,
            EnviarSemMovimentacao = true
        };

        await _database.SeedAsync(job);
        return job;
    }

    private static JobKey JobKeyFor(int idJobAgendado) =>
        new(JobConstants.NomeJob(idJobAgendado), JobConstants.JobGroup);

    private static TriggerKey TriggerKeyFor(int idJobAgendado) =>
        new(JobConstants.NomeJob(idJobAgendado), JobConstants.TriggerGroup);

    [Fact]
    public async Task DispararAgoraAsync_SemJobDetail_DisparaUmaVezSemRecorrencia()
    {
        var job = await CriarJobAsync();

        await _service.DispararAgoraAsync(job.IdJobAgendado);

        var jobKey = JobKeyFor(job.IdJobAgendado);
        Assert.NotNull(await _scheduler.GetJobDetail(jobKey));

        var manual = Assert.Single(await _scheduler.GetTriggersOfJob(jobKey));
        Assert.Equal(JobConstants.ManualTriggerGroup, manual.Key.Group);
        Assert.Equal(JobAgendadoOrigem.Manual.ToString(), manual.JobDataMap.GetString(JobConstants.OrigemKey));
        Assert.Equal(job.IdJobAgendado, manual.JobDataMap.GetInt(JobConstants.IdJobAgendadoKey));

        var simples = Assert.IsAssignableFrom<ISimpleTrigger>(manual);
        Assert.Equal(0, simples.RepeatCount);
        Assert.Equal(TimeSpan.Zero, simples.RepeatInterval);
        Assert.True(manual.StartTimeUtc <= DateTimeOffset.UtcNow.AddMinutes(1));
    }

    [Fact]
    public async Task DispararAgoraAsync_ComAgendamentoDiario_NaoAlteraRecorrenciaNemEstado()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);

        var jobKey = JobKeyFor(job.IdJobAgendado);
        var triggerKey = TriggerKeyFor(job.IdJobAgendado);
        var recorrente = await _scheduler.GetTrigger(triggerKey);
        Assert.NotNull(recorrente);

        var inicioRecorrente = recorrente.StartTimeUtc;
        var proximaRecorrente = recorrente.NextFireTimeUtc;

        await _service.DispararAgoraAsync(job.IdJobAgendado);

        var recorrenteDepois = await _scheduler.GetTrigger(triggerKey);
        Assert.NotNull(recorrenteDepois);
        Assert.Equal(inicioRecorrente, recorrenteDepois.StartTimeUtc);
        Assert.Equal(proximaRecorrente, recorrenteDepois.NextFireTimeUtc);
        Assert.Equal(
            JobAgendadoOrigem.Agendado.ToString(),
            recorrenteDepois.JobDataMap.GetString(JobConstants.OrigemKey));

        var triggers = await _scheduler.GetTriggersOfJob(jobKey);
        Assert.Equal(2, triggers.Count);
        Assert.Contains(triggers, item => item.Key.Equals(triggerKey));
        Assert.Contains(triggers, item => item.Key.Group == JobConstants.ManualTriggerGroup);

        await using var context = _database.CreateContext();
        var persistido = Assert.Single(await context.JobsAgendados.AsNoTracking().ToListAsync());
        Assert.True(persistido.Ativo);
        Assert.Equal(JobAgendadoFrequencia.Diaria, persistido.Frequencia);
        Assert.Equal(new TimeSpan(8, 30, 0), persistido.HoraDiaria);
    }

    [Fact]
    public async Task SincronizarAsync_FrequenciaDiaria_DeveUsarIntervaloEmDias()
    {
        var job = await CriarJobAsync();

        await _service.SincronizarAsync(job);

        var trigger = await _scheduler.GetTrigger(TriggerKeyFor(job.IdJobAgendado));
        var calendario = Assert.IsAssignableFrom<ICalendarIntervalTrigger>(trigger);
        Assert.Equal(1, calendario.RepeatInterval);
        Assert.Equal(IntervalUnit.Day, calendario.RepeatIntervalUnit);
        Assert.Equal(job.HoraDiaria, calendario.StartTimeUtc.LocalDateTime.TimeOfDay);
    }

    [Fact]
    public async Task SincronizarAsync_FrequenciaIntervalo_DeveManterTriggerSimples()
    {
        var job = await CriarJobAsync(JobAgendadoFrequencia.Intervalo);

        await _service.SincronizarAsync(job);

        var trigger = await _scheduler.GetTrigger(TriggerKeyFor(job.IdJobAgendado));
        var simples = Assert.IsAssignableFrom<ISimpleTrigger>(trigger);
        Assert.Equal(TimeSpan.FromMinutes(15), simples.RepeatInterval);
        Assert.Equal(-1, simples.RepeatCount);
    }

    [Fact]
    public async Task SincronizarAsync_FrequenciaSemanal_DeveUsarCronTriggerNosDiasEHorario()
    {
        var job = await CriarJobAsync(
            JobAgendadoFrequencia.Semanal,
            "12345",
            new TimeSpan(8, 0, 0));

        await _service.SincronizarAsync(job);

        var trigger = await _scheduler.GetTrigger(TriggerKeyFor(job.IdJobAgendado));
        var cron = Assert.IsAssignableFrom<ICronTrigger>(trigger);
        Assert.Contains("0 0 8", cron.CronExpressionString);
        Assert.Contains("MON", cron.CronExpressionString);
        Assert.Contains("TUE", cron.CronExpressionString);
        Assert.Contains("WED", cron.CronExpressionString);
        Assert.Contains("THU", cron.CronExpressionString);
        Assert.Contains("FRI", cron.CronExpressionString);
        Assert.DoesNotContain("SAT", cron.CronExpressionString);
        Assert.DoesNotContain("SUN", cron.CronExpressionString);
        Assert.Equal(JobConstants.FusoHorario, cron.TimeZone.Id);
        Assert.Equal(
            JobAgendadoOrigem.Agendado.ToString(),
            cron.JobDataMap.GetString(JobConstants.OrigemKey));
    }

    [Fact]
    public async Task SincronizarAsync_FrequenciaSemanal_RespeitaDiasSelecionados()
    {
        var job = await CriarJobAsync(
            JobAgendadoFrequencia.Semanal,
            "135",
            new TimeSpan(9, 15, 0));

        await _service.SincronizarAsync(job);

        var trigger = await _scheduler.GetTrigger(TriggerKeyFor(job.IdJobAgendado));
        var cron = Assert.IsAssignableFrom<ICronTrigger>(trigger);
        Assert.Contains("0 15 9", cron.CronExpressionString);
        Assert.Contains("MON", cron.CronExpressionString);
        Assert.Contains("WED", cron.CronExpressionString);
        Assert.Contains("FRI", cron.CronExpressionString);
        Assert.DoesNotContain("TUE", cron.CronExpressionString);
        Assert.DoesNotContain("THU", cron.CronExpressionString);

        var expressao = CronExpression.Parse(cron.CronExpressionString!).WithTimeZone(cron.TimeZone);
        var atual = new DateTimeOffset(2026, 11, 23, 9, 16, 0, TimeSpan.FromHours(-3));
        var dias = new List<DayOfWeek>();
        for (var indice = 0; indice < 6; indice++)
        {
            var proximo = expressao.GetNextValidTimeAfter(atual);
            Assert.True(proximo.HasValue);
            atual = proximo.Value;
            dias.Add(TimeZoneInfo.ConvertTime(atual, cron.TimeZone).DayOfWeek);
        }

        Assert.Equal(
            new[]
            {
                DayOfWeek.Wednesday, DayOfWeek.Friday, DayOfWeek.Monday,
                DayOfWeek.Wednesday, DayOfWeek.Friday, DayOfWeek.Monday
            },
            dias);
    }

    [Fact]
    public async Task SincronizarAsync_FrequenciaSemanal_NaoDeveDispararNoFimDeSemana()
    {
        var job = await CriarJobAsync(
            JobAgendadoFrequencia.Semanal,
            "12345",
            new TimeSpan(8, 0, 0));

        await _service.SincronizarAsync(job);

        var trigger = await _scheduler.GetTrigger(TriggerKeyFor(job.IdJobAgendado));
        var cron = Assert.IsAssignableFrom<ICronTrigger>(trigger);
        var expressao = CronExpression.Parse(cron.CronExpressionString!).WithTimeZone(cron.TimeZone);
        var atual = new DateTimeOffset(2026, 11, 23, 8, 1, 0, TimeSpan.FromHours(-3));

        var proximas = new List<DateTimeOffset>();
        for (var indice = 0; indice < 10; indice++)
        {
            var proximo = expressao.GetNextValidTimeAfter(atual);
            Assert.True(proximo.HasValue);
            atual = proximo.Value;
            proximas.Add(atual);
        }

        var locais = proximas
            .Select(data => TimeZoneInfo.ConvertTime(data, cron.TimeZone))
            .ToList();

        Assert.All(locais, data =>
        {
            Assert.DoesNotContain(data.DayOfWeek, new[] { DayOfWeek.Saturday, DayOfWeek.Sunday });
            Assert.Equal(8, data.Hour);
            Assert.Equal(0, data.Minute);
            Assert.Equal(0, data.Second);
        });
        Assert.Contains(locais, data => data.DayOfWeek == DayOfWeek.Monday);
        Assert.DoesNotContain(locais, data => data.DayOfWeek == DayOfWeek.Saturday);
        Assert.DoesNotContain(locais, data => data.DayOfWeek == DayOfWeek.Sunday);
    }

    [Fact]
    public async Task DispararAgoraAsync_ComFrequenciaSemanal_ContinuaIndependenteDoCron()
    {
        var job = await CriarJobAsync(
            JobAgendadoFrequencia.Semanal,
            "12345",
            new TimeSpan(8, 0, 0));
        await _service.SincronizarAsync(job);

        var triggerKey = TriggerKeyFor(job.IdJobAgendado);
        var cronAntes = await _scheduler.GetTrigger(triggerKey);
        Assert.NotNull(cronAntes);
        var proximaAntes = cronAntes.NextFireTimeUtc;

        await _service.DispararAgoraAsync(job.IdJobAgendado);

        var cronDepois = await _scheduler.GetTrigger(triggerKey);
        Assert.NotNull(cronDepois);
        Assert.Equal(proximaAntes, cronDepois.NextFireTimeUtc);

        var manual = (await _scheduler.GetTriggersOfJob(JobKeyFor(job.IdJobAgendado)))
            .Single(item => item.Key.Group == JobConstants.ManualTriggerGroup);
        var simples = Assert.IsAssignableFrom<ISimpleTrigger>(manual);
        Assert.Equal(0, simples.RepeatCount);
        Assert.Equal(JobAgendadoOrigem.Manual.ToString(), manual.JobDataMap.GetString(JobConstants.OrigemKey));
    }
}
