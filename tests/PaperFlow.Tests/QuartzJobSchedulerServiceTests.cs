using System.Collections.Specialized;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;
using Quartz;

namespace PaperFlow.Tests;

public class QuartzJobSchedulerServiceTests : IAsyncLifetime
{
    private SqliteTestDatabase _database = null!;
    private IScheduler _scheduler = null!;
    private TestLogger<QuartzJobSchedulerService> _logger = null!;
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
        _logger = new TestLogger<QuartzJobSchedulerService>();
        _service = new QuartzJobSchedulerService(_scheduler, _database.Factory, _logger);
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

    private async Task AtualizarJobAsync(int idJobAgendado, Action<JobAgendadoModel> alterar)
    {
        await using var context = _database.CreateContext();
        var job = await context.JobsAgendados.SingleAsync(item => item.IdJobAgendado == idJobAgendado);
        alterar(job);
        await context.SaveChangesAsync();
    }

    private async Task ExcluirJobAsync(int idJobAgendado)
    {
        await using var context = _database.CreateContext();
        var job = await context.JobsAgendados.SingleAsync(item => item.IdJobAgendado == idJobAgendado);
        context.JobsAgendados.Remove(job);
        await context.SaveChangesAsync();
    }

    private async Task<(bool PossuiJob, int Triggers, string Estados, int JobsBanco)> CapturarEstadoAsync(
        int idJobAgendado)
    {
        var jobKey = JobKeyFor(idJobAgendado);
        var possuiJob = await _scheduler.GetJobDetail(jobKey) != null;
        var triggers = await _scheduler.GetTriggersOfJob(jobKey);
        var estados = new List<string>();

        foreach (var trigger in triggers.OrderBy(item => item.Key.Group).ThenBy(item => item.Key.Name))
        {
            var estado = await _scheduler.GetTriggerState(trigger.Key);
            estados.Add($"{trigger.Key.Group}/{trigger.Key.Name}/{estado}/{trigger.NextFireTimeUtc:o}");
        }

        await using var context = _database.CreateContext();
        var jobsBanco = await context.JobsAgendados.CountAsync();
        return (possuiJob, triggers.Count, string.Join(";", estados), jobsBanco);
    }

    private QuartzJobSchedulerService CriarServicoComEspiao(out SchedulerMutationSpy espiao)
    {
        var scheduler = SchedulerMutationSpy.Criar(_scheduler, out espiao);
        return new QuartzJobSchedulerService(scheduler, _database.Factory, _logger);
    }

    private static DivergenciaAgendamento Divergencia(
        JobSchedulerDiagnostico diagnostico,
        string categoria) =>
        Assert.Single(diagnostico.Divergencias, item => item.Categoria == categoria);

    private static ItemReparoAgendamento Item(
        JobSchedulerReparo reparo,
        int idJobAgendado) =>
        Assert.Single(reparo.Itens, item => item.IdJobAgendado == idJobAgendado);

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

    [Fact]
    public async Task DiagnosticarAsync_ComBancoESchedulerConsistentes_NaoApontaDivergencias()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);

        var diagnostico = await _service.DiagnosticarAsync();

        Assert.Empty(diagnostico.ErrosConsultas);
        Assert.Empty(diagnostico.Divergencias);
        Assert.Equal(1, diagnostico.JobsBanco);
        Assert.Equal(1, diagnostico.JobDetailsPaperFlow);
        Assert.Equal(1, diagnostico.TriggersRecorrentes);
        Assert.Equal(0, diagnostico.TriggersManuais);
        Assert.Equal(0, diagnostico.FireInstancesAtivas);
        Assert.Contains(
            _logger.Entries,
            entry => entry.Level == LogLevel.Information &&
                entry.Message.Contains("Diagnóstico de agendamentos concluído.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DiagnosticarAsync_JobSemJobDetail_ApontaJobAusenteETriggerRecorrenteAusente()
    {
        var job = await CriarJobAsync();

        var diagnostico = await _service.DiagnosticarAsync();

        Assert.Empty(diagnostico.ErrosConsultas);
        Assert.NotNull(Divergencia(diagnostico, "JobAusenteQuartz"));
        Assert.NotNull(Divergencia(diagnostico, "TriggerRecorrenteAusente"));
        Assert.Equal(job.IdJobAgendado, Divergencia(diagnostico, "JobAusenteQuartz").IdJobAgendado);
    }

    [Fact]
    public async Task DiagnosticarAsync_JobOrfaoNoQuartz_ApontaJobETriggerOrfaos()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        await ExcluirJobAsync(job.IdJobAgendado);

        var diagnostico = await _service.DiagnosticarAsync();

        Assert.Empty(diagnostico.ErrosConsultas);
        Assert.NotNull(Divergencia(diagnostico, "JobOrfao"));
        Assert.NotNull(Divergencia(diagnostico, "TriggerRecorrenteOrfao"));
    }

    [Fact]
    public async Task DiagnosticarAsync_JobAtivoSemTrigger_ApontaTriggerRecorrenteAusente()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        await _scheduler.UnscheduleJob(TriggerKeyFor(job.IdJobAgendado));

        var diagnostico = await _service.DiagnosticarAsync();

        Assert.NotNull(Divergencia(diagnostico, "TriggerRecorrenteAusente"));
        Assert.DoesNotContain(diagnostico.Divergencias, item => item.Categoria == "TriggerRecorrenteOrfao");
    }

    [Fact]
    public async Task DiagnosticarAsync_JobAtivoComTriggerPausado_ApontaEstadoDivergente()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        await _scheduler.PauseTrigger(TriggerKeyFor(job.IdJobAgendado));

        var diagnostico = await _service.DiagnosticarAsync();

        Assert.NotNull(Divergencia(diagnostico, "EstadoDivergente"));
        Assert.DoesNotContain(diagnostico.Divergencias, item => item.Categoria == "ConfiguracaoDivergente");
    }

    [Fact]
    public async Task DiagnosticarAsync_JobInativoComTriggerAtivo_ApontaEstadoDivergente()
    {
        var job = await CriarJobAsync();
        await AtualizarJobAsync(job.IdJobAgendado, item => item.Ativo = false);
        job.Ativo = false;
        await _service.SincronizarAsync(job);
        await _scheduler.ResumeTrigger(TriggerKeyFor(job.IdJobAgendado));

        var diagnostico = await _service.DiagnosticarAsync();

        Assert.NotNull(Divergencia(diagnostico, "EstadoDivergente"));
    }

    [Fact]
    public async Task DiagnosticarAsync_ConfiguracaoAlteradaNoBanco_ApontaConfiguracaoDivergente()
    {
        var job = await CriarJobAsync(JobAgendadoFrequencia.Intervalo);
        await _service.SincronizarAsync(job);
        await AtualizarJobAsync(job.IdJobAgendado, item => item.IntervaloMinutos = 45);

        var diagnostico = await _service.DiagnosticarAsync();

        Assert.NotNull(Divergencia(diagnostico, "ConfiguracaoDivergente"));
        Assert.DoesNotContain(diagnostico.Divergencias, item => item.Categoria == "EstadoDivergente");
    }

    [Fact]
    public async Task DiagnosticarAsync_TriggerManualDeJobExistente_RegistraSemDivergencia()
    {
        var job = await CriarJobAsync();
        await _service.DispararAgoraAsync(job.IdJobAgendado);

        var diagnostico = await _service.DiagnosticarAsync();

        var manual = Assert.Single(diagnostico.TriggersManuaisDetalhes);
        Assert.True(manual.JobExistenteNoBanco);
        Assert.Equal(job.IdJobAgendado, manual.IdJobAgendado);
        Assert.Equal(1, diagnostico.TriggersManuais);
        Assert.DoesNotContain(diagnostico.Divergencias, item => item.Categoria == "TriggerManualOrfao");
    }

    [Fact]
    public async Task DiagnosticarAsync_TriggerManualDeJobExcluido_ApontaTriggerManualOrfao()
    {
        var job = await CriarJobAsync();
        await _service.DispararAgoraAsync(job.IdJobAgendado);
        await ExcluirJobAsync(job.IdJobAgendado);

        var diagnostico = await _service.DiagnosticarAsync();

        Assert.NotNull(Divergencia(diagnostico, "TriggerManualOrfao"));
        var manual = Assert.Single(diagnostico.TriggersManuaisDetalhes);
        Assert.False(manual.JobExistenteNoBanco);
    }

    [Fact]
    public async Task DiagnosticarAsync_IgnoraTriggersDeOutrosGrupos()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);

        var externo = TriggerBuilder.Create()
            .WithIdentity("externo", "outro-grupo")
            .ForJob(JobKeyFor(job.IdJobAgendado))
            .StartNow()
            .WithSchedule(SimpleScheduleBuilder.Create()
                .WithInterval(TimeSpan.FromDays(1))
                .RepeatForever())
            .Build();
        await _scheduler.ScheduleJob(externo, new ScheduleJobOptions());

        var diagnostico = await _service.DiagnosticarAsync();

        Assert.Equal(1, diagnostico.TriggersRecorrentes);
        Assert.DoesNotContain(diagnostico.Divergencias, item => item.Categoria == "TriggerRecorrenteOrfao");
    }

    [Fact]
    public async Task DiagnosticarAsync_ComExecucaoAtiva_MarcaDivergenciaComExecucaoAtiva()
    {
        JobBlocante.Reset();
        await _scheduler.Start();

        try
        {
            var job = await CriarJobAsync();
            var jobKey = JobKeyFor(job.IdJobAgendado);

            await _scheduler.AddJob(
                JobBuilder.Create<JobBlocante>()
                    .WithIdentity(jobKey)
                    .UsingJobData(JobConstants.IdJobAgendadoKey, job.IdJobAgendado)
                    .Build(),
                new AddJobOptions { StoreNonDurableWhileAwaitingScheduling = true });

            var trigger = TriggerBuilder.Create()
                .WithIdentity(TriggerKeyFor(job.IdJobAgendado))
                .ForJob(jobKey)
                .UsingJobData(JobConstants.IdJobAgendadoKey, job.IdJobAgendado)
                .UsingJobData(JobConstants.OrigemKey, JobAgendadoOrigem.Agendado.ToString())
                .StartNow()
                .WithSchedule(SimpleScheduleBuilder.Create()
                    .WithInterval(TimeSpan.FromMinutes(5))
                    .RepeatForever())
                .Build();
            await _scheduler.ScheduleJob(trigger, new ScheduleJobOptions { Replace = true });

            await JobBlocante.Iniciado.WaitAsync(TimeSpan.FromSeconds(10));

            var diagnostico = await _service.DiagnosticarAsync();

            Assert.Equal(1, diagnostico.FireInstancesAtivas);
            Assert.Contains(diagnostico.Divergencias, item => item.ExecucaoAtiva);
        }
        finally
        {
            JobBlocante.Liberar();
        }
    }

    [Fact]
    public async Task DiagnosticarAsync_Repetido_NaoAlteraEstadoNemResultado()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        await _service.DispararAgoraAsync(job.IdJobAgendado);

        var estadoAntes = await CapturarEstadoAsync(job.IdJobAgendado);
        var primeiro = await _service.DiagnosticarAsync();
        var segundo = await _service.DiagnosticarAsync();
        var estadoDepois = await CapturarEstadoAsync(job.IdJobAgendado);

        Assert.Equal(estadoAntes, estadoDepois);
        Assert.Equal(
            primeiro.Divergencias.Select(item => item.Categoria),
            segundo.Divergencias.Select(item => item.Categoria));
        Assert.Equal(primeiro.TriggersManuaisDetalhes.Count, segundo.TriggersManuaisDetalhes.Count);
        Assert.Empty(primeiro.ErrosConsultas);
        Assert.Empty(segundo.ErrosConsultas);
    }

    [Fact]
    public async Task DiagnosticarAsync_FalhaNaConsultaDoBanco_RegistraErroSemDivergencias()
    {
        var servico = new QuartzJobSchedulerService(
            _scheduler,
            new FabricaPersistenciaFalha(),
            _logger);

        var diagnostico = await servico.DiagnosticarAsync();

        Assert.Contains("Banco", diagnostico.ErrosConsultas);
        Assert.Empty(diagnostico.Divergencias);
        Assert.Contains(
            _logger.Entries,
            entry => entry.Level == LogLevel.Error &&
                string.Equals(entry.Values["Origem"] as string, "Banco", StringComparison.Ordinal));
        Assert.DoesNotContain("segredo", _logger.Entries.Select(item => item.Message));
        Assert.DoesNotContain(
            "segredo",
            _logger.Entries.SelectMany(item => item.Values.Values).OfType<string>());
    }

    [Fact]
    public async Task RepararAsync_JobAusenteNoQuartz_RecriaJobDetailETrigger()
    {
        var job = await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);

        var reparo = await servico.RepararAsync();

        Assert.True(reparo.Sucesso);
        Assert.Equal(1, reparo.JobsAnalisados);
        Assert.Equal(1, reparo.JobsCriadosOuCorrigidos);
        Assert.Equal(1, reparo.TriggersCriadasOuCorrigidas);

        var jobKey = JobKeyFor(job.IdJobAgendado);
        var triggerKey = TriggerKeyFor(job.IdJobAgendado);
        Assert.NotNull(await _scheduler.GetJobDetail(jobKey));
        var trigger = await _scheduler.GetTrigger(triggerKey);
        Assert.NotNull(trigger);
        Assert.Equal(TriggerState.Normal, await _scheduler.GetTriggerState(triggerKey));

        Assert.Equal(1, espiao.Quantidade("AddJob"));
        Assert.Equal(1, espiao.Quantidade("ScheduleJob"));
        Assert.Equal(0, espiao.Quantidade("RescheduleJob"));
        Assert.Equal(0, espiao.Quantidade("PauseTrigger"));
        Assert.Equal(0, espiao.Quantidade("ResumeTrigger"));

        var item = Item(reparo, job.IdJobAgendado);
        Assert.Equal("Corrigido", item.Situacao);
        Assert.Contains("JobDetailCriado", item.Operacoes);
        Assert.Contains("TriggerCriada", item.Operacoes);
    }

    [Fact]
    public async Task RepararAsync_JobDetailDivergente_CorrigeConfiguracao()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        var jobKey = JobKeyFor(job.IdJobAgendado);

        await _scheduler.AddJob(
            JobBuilder.Create<MovimentoPedidosJob>()
                .WithIdentity(jobKey)
                .UsingJobData(JobConstants.IdJobAgendadoKey, -1)
                .Build(),
            new AddJobOptions
            {
                Replace = true,
                StoreNonDurableWhileAwaitingScheduling = true
            });

        var servico = CriarServicoComEspiao(out var espiao);
        var reparo = await servico.RepararAsync();

        var detalhe = await _scheduler.GetJobDetail(jobKey);
        Assert.NotNull(detalhe);
        Assert.Equal(job.IdJobAgendado, detalhe.JobDataMap.GetInt(JobConstants.IdJobAgendadoKey));
        Assert.True(detalhe.ConcurrentExecutionDisallowed);
        Assert.Equal(1, espiao.Quantidade("AddJob"));
        Assert.Equal(0, espiao.Quantidade("ScheduleJob"));
        Assert.Equal(0, espiao.Quantidade("RescheduleJob"));
        Assert.Contains("JobDetailCorrigido", Item(reparo, job.IdJobAgendado).Operacoes);
    }

    [Fact]
    public async Task RepararAsync_TriggerRecorrenteAusenteParaJobAtivo_CriaTrigger()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        await _scheduler.UnscheduleJob(TriggerKeyFor(job.IdJobAgendado));

        var servico = CriarServicoComEspiao(out var espiao);
        var reparo = await servico.RepararAsync();

        var triggerKey = TriggerKeyFor(job.IdJobAgendado);
        Assert.NotNull(await _scheduler.GetJobDetail(JobKeyFor(job.IdJobAgendado)));
        Assert.NotNull(await _scheduler.GetTrigger(triggerKey));
        Assert.Equal(TriggerState.Normal, await _scheduler.GetTriggerState(triggerKey));
        Assert.Equal(1, espiao.Quantidade("ScheduleJob"));
        Assert.Equal(1, espiao.Quantidade("AddJob"));
        Assert.Equal(0, espiao.Quantidade("ResumeTrigger"));
        Assert.Contains("JobDetailCriado", Item(reparo, job.IdJobAgendado).Operacoes);
        Assert.Contains("TriggerCriada", Item(reparo, job.IdJobAgendado).Operacoes);
    }

    [Fact]
    public async Task RepararAsync_JobInativoSemTrigger_NaoCriaRecursos()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        await AtualizarJobAsync(job.IdJobAgendado, item => item.Ativo = false);
        await _scheduler.UnscheduleJob(TriggerKeyFor(job.IdJobAgendado));

        var servico = CriarServicoComEspiao(out var espiao);
        var reparo = await servico.RepararAsync();

        Assert.True(reparo.Sucesso);
        Assert.Equal(1, reparo.JobsAnalisados);
        Assert.Equal(0, reparo.JobsCriadosOuCorrigidos);
        Assert.Equal(0, reparo.TriggersCriadasOuCorrigidas);
        Assert.Equal(0, espiao.Total);
        Assert.Null(await _scheduler.GetJobDetail(JobKeyFor(job.IdJobAgendado)));
        Assert.Null(await _scheduler.GetTrigger(TriggerKeyFor(job.IdJobAgendado)));
        Assert.Equal("Consistente", Item(reparo, job.IdJobAgendado).Situacao);
    }

    [Fact]
    public async Task RepararAsync_JobInativoComTriggerAtiva_PausaTrigger()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        await AtualizarJobAsync(job.IdJobAgendado, item => item.Ativo = false);
        var triggerKey = TriggerKeyFor(job.IdJobAgendado);
        await _scheduler.ResumeTrigger(triggerKey);

        var servico = CriarServicoComEspiao(out var espiao);
        var reparo = await servico.RepararAsync();

        Assert.Equal(TriggerState.Paused, await _scheduler.GetTriggerState(triggerKey));
        Assert.Equal(1, espiao.Quantidade("PauseTrigger"));
        Assert.Equal(0, espiao.Quantidade("ResumeTrigger"));
        Assert.Equal(0, espiao.Quantidade("ScheduleJob"));
        Assert.Equal(0, espiao.Quantidade("RescheduleJob"));
        Assert.Contains("TriggerPausada", Item(reparo, job.IdJobAgendado).Operacoes);
    }

    [Fact]
    public async Task RepararAsync_JobAtivoComTriggerPausada_ReativaTrigger()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        var triggerKey = TriggerKeyFor(job.IdJobAgendado);
        await _scheduler.PauseTrigger(triggerKey);

        var servico = CriarServicoComEspiao(out var espiao);
        var reparo = await servico.RepararAsync();

        Assert.Equal(TriggerState.Normal, await _scheduler.GetTriggerState(triggerKey));
        Assert.Equal(1, espiao.Quantidade("ResumeTrigger"));
        Assert.Equal(0, espiao.Quantidade("PauseTrigger"));
        Assert.Equal(0, espiao.Quantidade("RescheduleJob"));
        Assert.Contains("TriggerReativada", Item(reparo, job.IdJobAgendado).Operacoes);
    }

    [Fact]
    public async Task RepararAsync_TriggerComParametrosDivergentes_CorrigeConfiguracao()
    {
        var job = await CriarJobAsync(JobAgendadoFrequencia.Intervalo);
        await _service.SincronizarAsync(job);
        await AtualizarJobAsync(job.IdJobAgendado, item => item.IntervaloMinutos = 45);

        var servico = CriarServicoComEspiao(out var espiao);
        var reparo = await servico.RepararAsync();

        var trigger = await _scheduler.GetTrigger(TriggerKeyFor(job.IdJobAgendado));
        var simples = Assert.IsAssignableFrom<ISimpleTrigger>(trigger);
        Assert.Equal(TimeSpan.FromMinutes(45), simples.RepeatInterval);
        Assert.Equal(1, espiao.Quantidade("RescheduleJob"));
        Assert.Equal(0, espiao.Quantidade("ScheduleJob"));
        Assert.Equal(0, espiao.Quantidade("AddJob"));
        Assert.Contains("TriggerCorrigida", Item(reparo, job.IdJobAgendado).Operacoes);
    }

    [Fact]
    public async Task RepararAsync_JobComExecucaoAtiva_RegistraPendenciaSemMutar()
    {
        JobBlocante.Reset();
        await _scheduler.Start();

        try
        {
            var job = await CriarJobAsync();
            var jobKey = JobKeyFor(job.IdJobAgendado);

            await _scheduler.AddJob(
                JobBuilder.Create<JobBlocante>()
                    .WithIdentity(jobKey)
                    .UsingJobData(JobConstants.IdJobAgendadoKey, job.IdJobAgendado)
                    .Build(),
                new AddJobOptions { StoreNonDurableWhileAwaitingScheduling = true });

            var trigger = TriggerBuilder.Create()
                .WithIdentity(TriggerKeyFor(job.IdJobAgendado))
                .ForJob(jobKey)
                .UsingJobData(JobConstants.IdJobAgendadoKey, job.IdJobAgendado)
                .UsingJobData(JobConstants.OrigemKey, JobAgendadoOrigem.Agendado.ToString())
                .StartNow()
                .WithSchedule(SimpleScheduleBuilder.Create()
                    .WithInterval(TimeSpan.FromMinutes(5))
                    .RepeatForever())
                .Build();
            await _scheduler.ScheduleJob(trigger, new ScheduleJobOptions { Replace = true });

            await JobBlocante.Iniciado.WaitAsync(TimeSpan.FromSeconds(10));

            var servico = CriarServicoComEspiao(out var espiao);
            var reparo = await servico.RepararAsync();

            Assert.Equal(1, reparo.ItensPendentesPorExecucao);
            Assert.False(reparo.Sucesso);
            Assert.Equal("PendenteExecucao", Item(reparo, job.IdJobAgendado).Situacao);
            Assert.Equal(0, espiao.Total);
        }
        finally
        {
            JobBlocante.Liberar();
        }
    }

    [Fact]
    public async Task RepararAsync_TriggerManual_PreservadaIntegralmente()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        await _service.DispararAgoraAsync(job.IdJobAgendado);

        var manualKey = (await _scheduler.GetTriggersOfJob(JobKeyFor(job.IdJobAgendado)))
            .Single(item => item.Key.Group == JobConstants.ManualTriggerGroup)
            .Key;
        var manualAntes = await _scheduler.GetTrigger(manualKey);
        Assert.NotNull(manualAntes);

        var servico = CriarServicoComEspiao(out var espiao);
        var reparo = await servico.RepararAsync();

        var manualDepois = await _scheduler.GetTrigger(manualKey);
        Assert.NotNull(manualDepois);
        Assert.Equal(manualAntes.NextFireTimeUtc, manualDepois.NextFireTimeUtc);
        Assert.Equal(manualAntes.StartTimeUtc, manualDepois.StartTimeUtc);
        Assert.Equal(
            JobAgendadoOrigem.Manual.ToString(),
            manualDepois.JobDataMap.GetString(JobConstants.OrigemKey));
        Assert.Equal(0, espiao.Total);
        Assert.True(reparo.Sucesso);
    }

    [Fact]
    public async Task RepararAsync_JobOrfao_PreservadoNoQuartz()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        var jobKey = JobKeyFor(job.IdJobAgendado);
        var triggerKey = TriggerKeyFor(job.IdJobAgendado);
        await ExcluirJobAsync(job.IdJobAgendado);

        var servico = CriarServicoComEspiao(out var espiao);
        var reparo = await servico.RepararAsync();

        Assert.NotNull(await _scheduler.GetJobDetail(jobKey));
        Assert.NotNull(await _scheduler.GetTrigger(triggerKey));
        Assert.Equal(0, reparo.JobsAnalisados);
        Assert.Equal(0, espiao.Total);
    }

    [Fact]
    public async Task RepararAsync_TriggerOrfao_PreservadaNoQuartz()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        var orfaoKey = new TriggerKey(JobConstants.NomeJob(999999), JobConstants.TriggerGroup);
        var orfao = TriggerBuilder.Create()
            .WithIdentity(orfaoKey)
            .ForJob(JobKeyFor(job.IdJobAgendado))
            .StartAt(DateTimeOffset.UtcNow.AddDays(1))
            .WithSchedule(SimpleScheduleBuilder.Create()
                .WithInterval(TimeSpan.FromDays(1))
                .RepeatForever())
            .Build();
        await _scheduler.ScheduleJob(orfao, new ScheduleJobOptions());
        var orfaoAntes = await _scheduler.GetTrigger(orfaoKey);
        Assert.NotNull(orfaoAntes);
        var proximoAntes = orfaoAntes.NextFireTimeUtc;

        var servico = CriarServicoComEspiao(out var espiao);
        var reparo = await servico.RepararAsync();

        var orfaoDepois = await _scheduler.GetTrigger(orfaoKey);
        Assert.NotNull(orfaoDepois);
        Assert.Equal(proximoAntes, orfaoDepois.NextFireTimeUtc);
        Assert.Equal(0, espiao.Total);
        Assert.True(reparo.Sucesso);
    }

    [Fact]
    public async Task RepararAsync_RecursosDeOutrosGrupos_Preservados()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        var externoKey = new TriggerKey("externo", "outro-grupo");
        var externo = TriggerBuilder.Create()
            .WithIdentity(externoKey)
            .ForJob(JobKeyFor(job.IdJobAgendado))
            .StartAt(DateTimeOffset.UtcNow.AddDays(1))
            .WithSchedule(SimpleScheduleBuilder.Create()
                .WithInterval(TimeSpan.FromDays(1))
                .RepeatForever())
            .Build();
        await _scheduler.ScheduleJob(externo, new ScheduleJobOptions());
        var externoAntes = await _scheduler.GetTrigger(externoKey);
        Assert.NotNull(externoAntes);
        var proximoAntes = externoAntes.NextFireTimeUtc;

        var servico = CriarServicoComEspiao(out var espiao);
        await servico.RepararAsync();

        var externoDepois = await _scheduler.GetTrigger(externoKey);
        Assert.NotNull(externoDepois);
        Assert.Equal(proximoAntes, externoDepois.NextFireTimeUtc);
        Assert.Equal(0, espiao.Total);
    }

    [Fact]
    public async Task RepararAsync_SegundaExecucao_SemMutacoesDesnecessarias()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        await _scheduler.UnscheduleJob(TriggerKeyFor(job.IdJobAgendado));

        var servico = CriarServicoComEspiao(out var espiao);
        var primeiro = await servico.RepararAsync();
        var totalAposPrimeiro = espiao.Total;

        var segundo = await servico.RepararAsync();

        Assert.Equal(1, primeiro.TriggersCriadasOuCorrigidas);
        Assert.Equal(totalAposPrimeiro, espiao.Total);
        Assert.Equal(0, segundo.JobsCriadosOuCorrigidos);
        Assert.Equal(0, segundo.TriggersCriadasOuCorrigidas);
        Assert.Equal(1, segundo.RecursosConsistentes);
        Assert.True(segundo.Sucesso);
        Assert.Empty(Item(segundo, job.IdJobAgendado).Operacoes);
    }

    [Fact]
    public async Task RepararAsync_FalhaEmUmJob_DemaisJobsContinuamSendoProcessados()
    {
        var jobA = await CriarJobAsync(JobAgendadoFrequencia.Intervalo);
        var jobB = await CriarJobAsync(JobAgendadoFrequencia.Intervalo);
        await _service.SincronizarAsync(jobA);
        await _service.SincronizarAsync(jobB);
        await AtualizarJobAsync(jobA.IdJobAgendado, item => item.IntervaloMinutos = 45);
        await AtualizarJobAsync(jobB.IdJobAgendado, item => item.IntervaloMinutos = 60);

        var servico = CriarServicoComEspiao(out var espiao);
        espiao.MetodoQueFalha = "RescheduleJob";
        espiao.ChaveQueFalha = TriggerKeyFor(jobA.IdJobAgendado).ToString();

        var reparo = await servico.RepararAsync();

        Assert.Equal(2, reparo.JobsAnalisados);
        Assert.Equal(1, reparo.FalhasPorItem);
        Assert.False(reparo.Sucesso);
        Assert.Equal("Falha", Item(reparo, jobA.IdJobAgendado).Situacao);
        Assert.Equal("Corrigido", Item(reparo, jobB.IdJobAgendado).Situacao);

        var triggerB = await _scheduler.GetTrigger(TriggerKeyFor(jobB.IdJobAgendado));
        var simplesB = Assert.IsAssignableFrom<ISimpleTrigger>(triggerB);
        Assert.Equal(TimeSpan.FromMinutes(60), simplesB.RepeatInterval);

        Assert.Contains(
            _logger.Entries,
            entry => entry.Level == LogLevel.Error &&
                entry.Values.TryGetValue("IdJobAgendado", out var valor) &&
                Equals(valor, jobA.IdJobAgendado));
        Assert.DoesNotContain("segredo", _logger.Entries.Select(entry => entry.Message));
        Assert.DoesNotContain(
            "segredo",
            _logger.Entries.SelectMany(entry => entry.Values.Values).OfType<string>());
    }

    [Fact]
    public async Task RepararAsync_FalhaNaConsulta_RegistraErroSemMutacoes()
    {
        var servico = new QuartzJobSchedulerService(
            _scheduler,
            new FabricaPersistenciaFalha(),
            _logger);

        var reparo = await servico.RepararAsync();

        Assert.Contains("Banco", reparo.ErrosConsultas);
        Assert.Empty(reparo.Itens);
        Assert.Equal(0, reparo.JobsAnalisados);
        Assert.False(reparo.Sucesso);
        Assert.Contains(
            _logger.Entries,
            entry => entry.Level == LogLevel.Error &&
                string.Equals(entry.Values["Origem"] as string, "Banco", StringComparison.Ordinal));
        Assert.DoesNotContain("segredo", _logger.Entries.Select(entry => entry.Message));
        Assert.DoesNotContain(
            "segredo",
            _logger.Entries.SelectMany(entry => entry.Values.Values).OfType<string>());
    }

    private sealed class JobBlocante : IJob
    {
        private static TaskCompletionSource<bool> _iniciado = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private static TaskCompletionSource<bool> _liberar = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public static Task Iniciado => _iniciado.Task;

        public static void Reset()
        {
            _iniciado = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _liberar = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public static void Liberar() => _liberar.TrySetResult(true);

        public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
        {
            _iniciado.TrySetResult(true);
            await _liberar.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class FabricaPersistenciaFalha : IDbContextFactory<PaperFlowContext>
    {
        public PaperFlowContext CreateDbContext() =>
            throw new InvalidOperationException("Falha secreta=123");

        public Task<PaperFlowContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Falha secreta=123");
    }
}
