using System.Collections.Specialized;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;
using PaperFlow.Validators;
using Quartz;

namespace PaperFlow.Tests;

public class QuartzJobSchedulerServiceTests : IAsyncLifetime
{
    private static readonly TimeSpan TempoLimite = TimeSpan.FromSeconds(10);

    private SqliteTestDatabase _database = null!;
    private IScheduler _scheduler = null!;
    private JobSchedulerSerialization _serializacao = null!;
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
        _serializacao = new JobSchedulerSerialization();
        _logger = new TestLogger<QuartzJobSchedulerService>();
        _service = new QuartzJobSchedulerService(_scheduler, _database.Factory, _serializacao, _logger);
    }

    public async Task DisposeAsync()
    {
        await _scheduler.Shutdown(false);
        await _database.DisposeAsync();
        _serializacao.Dispose();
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
        return new QuartzJobSchedulerService(scheduler, _database.Factory, _serializacao, _logger);
    }

    private static FireInstance CriarFireInstance(string id, TriggerKey triggerKey, JobKey jobKey) =>
        new(
            id,
            triggerKey,
            jobKey,
            "instancia-teste",
            FireInstanceState.Executing,
            DateTimeOffset.UtcNow,
            null,
            triggerKey.Group);

    private static ITrigger CriarTriggerOrfao(int id, JobKey jobKey) =>
        TriggerBuilder.Create()
            .WithIdentity(new TriggerKey(JobConstants.NomeJob(id), JobConstants.TriggerGroup))
            .ForJob(jobKey)
            .StartAt(DateTimeOffset.UtcNow.AddDays(1))
            .WithSchedule(SimpleScheduleBuilder.Create()
                .WithInterval(TimeSpan.FromDays(1))
                .RepeatForever())
            .Build();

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
    public async Task DispararAgoraAsync_ViaInterfaceDeDispatch_PreservaComportamentoEGate()
    {
        var job = await CriarJobAsync();
        IJobSchedulerDispatch dispatch = _service;

        await dispatch.DispararAgoraAsync(job.IdJobAgendado);

        var manual = Assert.Single(await _scheduler.GetTriggersOfJob(JobKeyFor(job.IdJobAgendado)));
        Assert.Equal(JobConstants.ManualTriggerGroup, manual.Key.Group);
        using var posse = await _serializacao.EnterAsync();
    }

    [Fact]
    public async Task DispararAgoraAsync_ViaInterfaceDeDispatch_QuandoFalha_LiberaGate()
    {
        IJobSchedulerDispatch dispatch = _service;

        var excecao = await Assert.ThrowsAsync<InvalidOperationException>(
            () => dispatch.DispararAgoraAsync(999999));

        Assert.Equal("Job agendado não encontrado.", excecao.Message);
        using var posse = await _serializacao.EnterAsync();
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
        var inicio = TimeZoneInfo.ConvertTime(calendario.StartTimeUtc, PaperFlowTime.FusoHorario);
        Assert.Equal(1, calendario.RepeatInterval);
        Assert.Equal(IntervalUnit.Day, calendario.RepeatIntervalUnit);
        Assert.Equal(job.HoraDiaria, inicio.TimeOfDay);
    }

    [Fact]
    public async Task SincronizarAsync_FrequenciaDiaria_DeveCalcularInicioNoFusoConfigurado()
    {
        var agora = PaperFlowTime.Agora;
        var hora = agora.AddHours(2);
        var job = await CriarJobAsync(
            horaDiaria: new TimeSpan(hora.Hour, hora.Minute, 0));

        await _service.SincronizarAsync(job);

        var trigger = await _scheduler.GetTrigger(TriggerKeyFor(job.IdJobAgendado));
        var calendario = Assert.IsAssignableFrom<ICalendarIntervalTrigger>(trigger);
        var esperado = new DateTimeOffset(
            agora.Year, agora.Month, agora.Day, hora.Hour, hora.Minute, 0, agora.Offset);
        if (esperado <= agora)
        {
            esperado = esperado.AddDays(1);
        }

        Assert.Equal(esperado.UtcDateTime, calendario.StartTimeUtc.UtcDateTime);
        Assert.Equal(
            PaperFlowTime.FusoHorario.GetUtcOffset(calendario.StartTimeUtc),
            calendario.StartTimeUtc.Offset);
    }

    [Fact]
    public async Task SincronizarAsync_FrequenciaIntervalo_DeveUsarOffsetDoFusoConfigurado()
    {
        var job = await CriarJobAsync(JobAgendadoFrequencia.Intervalo);
        var antes = PaperFlowTime.Agora.AddMinutes(job.IntervaloMinutos!.Value);

        await _service.SincronizarAsync(job);

        var depois = PaperFlowTime.Agora.AddMinutes(job.IntervaloMinutos.Value);
        var trigger = await _scheduler.GetTrigger(TriggerKeyFor(job.IdJobAgendado));
        var simples = Assert.IsAssignableFrom<ISimpleTrigger>(trigger);
        Assert.InRange(simples.StartTimeUtc.UtcDateTime, antes.UtcDateTime, depois.UtcDateTime);
        Assert.Equal(
            PaperFlowTime.FusoHorario.GetUtcOffset(simples.StartTimeUtc),
            simples.StartTimeUtc.Offset);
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
    public async Task Manutencao_ViaInterfaceEspecifica_DeveDiagnosticarEReparar()
    {
        var job = await CriarJobAsync();
        IJobSchedulerManutencao manutencao = _service;

        var diagnostico = await manutencao.DiagnosticarAsync();
        Assert.Empty(diagnostico.ErrosConsultas);
        Assert.NotNull(Divergencia(diagnostico, "JobAusenteQuartz"));

        var reparo = await manutencao.RepararAsync();

        Assert.True(reparo.Sucesso);
        Assert.Equal(1, reparo.JobsCriadosOuCorrigidos);
        Assert.NotNull(await _scheduler.GetJobDetail(JobKeyFor(job.IdJobAgendado)));
    }

    [Fact]
    public async Task Manutencao_ViaInterfaceEspecifica_QuandoConsultaFalha_DevePreservarPolitica()
    {
        var servico = new QuartzJobSchedulerService(
            _scheduler,
            new FabricaPersistenciaFalha(),
            _serializacao,
            _logger);
        IJobSchedulerManutencao manutencao = servico;

        var diagnostico = await manutencao.DiagnosticarAsync();
        var reparo = await manutencao.RepararAsync();

        Assert.Contains("Banco", diagnostico.ErrosConsultas);
        Assert.Empty(diagnostico.Divergencias);
        Assert.Contains("Banco", reparo.ErrosConsultas);
        Assert.Empty(reparo.Itens);
        Assert.False(reparo.Sucesso);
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
        var job = await CriarJobAsync();
        var jobKey = JobKeyFor(job.IdJobAgendado);
        var triggerKey = TriggerKeyFor(job.IdJobAgendado);

        await _scheduler.AddJob(
            JobBuilder.Create<JobBlocante>()
                .WithIdentity(jobKey)
                .UsingJobData(JobConstants.IdJobAgendadoKey, job.IdJobAgendado)
                .Build(),
            new AddJobOptions { StoreNonDurableWhileAwaitingScheduling = true });

        var trigger = TriggerBuilder.Create()
            .WithIdentity(triggerKey)
            .ForJob(jobKey)
            .UsingJobData(JobConstants.IdJobAgendadoKey, job.IdJobAgendado)
            .UsingJobData(JobConstants.OrigemKey, JobAgendadoOrigem.Agendado.ToString())
            .StartNow()
            .WithSchedule(SimpleScheduleBuilder.Create()
                .WithInterval(TimeSpan.FromMinutes(5))
                .RepeatForever())
            .Build();
        await _scheduler.ScheduleJob(trigger, new ScheduleJobOptions { Replace = true });

        var servico = CriarServicoComEspiao(out var espiao);
        espiao.FireInstancesParaConsulta = new[]
        {
            CriarFireInstance("fire-diagnostico", triggerKey, jobKey)
        };

        var diagnostico = await servico.DiagnosticarAsync();

        Assert.Equal(1, diagnostico.FireInstancesAtivas);
        Assert.Contains(diagnostico.Divergencias, item => item.ExecucaoAtiva);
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
            _serializacao,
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
        var job = await CriarJobAsync();
        var jobKey = JobKeyFor(job.IdJobAgendado);
        var triggerKey = TriggerKeyFor(job.IdJobAgendado);

        await _scheduler.AddJob(
            JobBuilder.Create<JobBlocante>()
                .WithIdentity(jobKey)
                .UsingJobData(JobConstants.IdJobAgendadoKey, job.IdJobAgendado)
                .Build(),
            new AddJobOptions { StoreNonDurableWhileAwaitingScheduling = true });

        var trigger = TriggerBuilder.Create()
            .WithIdentity(triggerKey)
            .ForJob(jobKey)
            .UsingJobData(JobConstants.IdJobAgendadoKey, job.IdJobAgendado)
            .UsingJobData(JobConstants.OrigemKey, JobAgendadoOrigem.Agendado.ToString())
            .StartNow()
            .WithSchedule(SimpleScheduleBuilder.Create()
                .WithInterval(TimeSpan.FromMinutes(5))
                .RepeatForever())
            .Build();
        await _scheduler.ScheduleJob(trigger, new ScheduleJobOptions { Replace = true });

        var servico = CriarServicoComEspiao(out var espiao);
        espiao.FireInstancesParaConsulta = new[]
        {
            CriarFireInstance("fire-reparo", triggerKey, jobKey)
        };

        var reparo = await servico.RepararAsync();

        Assert.Equal(1, reparo.ItensPendentesPorExecucao);
        Assert.False(reparo.Sucesso);
        Assert.Equal("PendenteExecucao", Item(reparo, job.IdJobAgendado).Situacao);
        Assert.Equal(0, espiao.Total);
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
        Assert.Empty(reparo.ItensLimpeza);
        Assert.Equal(0, reparo.RecursosOrfaosPendentesDePreservacao);
        Assert.True(reparo.Sucesso);
    }

    [Fact]
    public async Task RepararAsync_JobOrfao_RemoveJobDetailETrigger()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        var jobKey = JobKeyFor(job.IdJobAgendado);
        var triggerKey = TriggerKeyFor(job.IdJobAgendado);
        await ExcluirJobAsync(job.IdJobAgendado);

        var servico = CriarServicoComEspiao(out var espiao);
        var reparo = await servico.RepararAsync();

        Assert.Null(await _scheduler.GetJobDetail(jobKey));
        Assert.Null(await _scheduler.GetTrigger(triggerKey));
        Assert.Equal(0, reparo.JobsAnalisados);
        Assert.Equal(1, espiao.Quantidade("UnscheduleJob"));
        Assert.Equal(1, espiao.Quantidade("DeleteJob"));
        Assert.Equal(2, reparo.RecursosOrfaosIdentificados);
        Assert.Equal(2, reparo.RecursosRemovidos);
        Assert.True(reparo.Sucesso);
        Assert.Contains(reparo.ItensLimpeza, item =>
            item.Tipo == "TriggerRecorrenteOrfao" &&
            item.Chave == triggerKey.ToString() &&
            item.Situacao == "Removido" &&
            item.Operacoes.Contains("TriggerRemovida"));
        Assert.Contains(reparo.ItensLimpeza, item =>
            item.Tipo == "JobDetailOrfao" &&
            item.Chave == jobKey.ToString() &&
            item.Situacao == "Removido" &&
            item.Operacoes.Contains("JobRemovido"));
    }

    [Fact]
    public async Task RepararAsync_TriggerOrfao_RemoveSemAlterarJobDoBanco()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        var triggerKeyValida = TriggerKeyFor(job.IdJobAgendado);
        var validaAntes = await _scheduler.GetTrigger(triggerKeyValida);
        Assert.NotNull(validaAntes);

        var orfao = CriarTriggerOrfao(999999, JobKeyFor(job.IdJobAgendado));
        await _scheduler.ScheduleJob(orfao, new ScheduleJobOptions());
        Assert.NotNull(await _scheduler.GetTrigger(orfao.Key));

        var servico = CriarServicoComEspiao(out var espiao);
        var reparo = await servico.RepararAsync();

        Assert.Null(await _scheduler.GetTrigger(orfao.Key));
        Assert.NotNull(await _scheduler.GetJobDetail(JobKeyFor(job.IdJobAgendado)));
        var validaDepois = await _scheduler.GetTrigger(triggerKeyValida);
        Assert.NotNull(validaDepois);
        Assert.Equal(validaAntes.NextFireTimeUtc, validaDepois.NextFireTimeUtc);
        Assert.Equal(1, espiao.Quantidade("UnscheduleJob"));
        Assert.Equal(0, espiao.Quantidade("DeleteJob"));
        Assert.Equal(1, espiao.Total);
        Assert.Equal(1, reparo.RecursosOrfaosIdentificados);
        Assert.Equal(1, reparo.RecursosRemovidos);
        Assert.True(reparo.Sucesso);
        Assert.Contains(reparo.ItensLimpeza, item =>
            item.Tipo == "TriggerRecorrenteOrfao" &&
            item.Chave == orfao.Key.ToString() &&
            item.Situacao == "Removido" &&
            item.Operacoes.Contains("TriggerRemovida"));
    }

    [Fact]
    public async Task RepararAsync_TriggerManualOrfao_RemoveSemAlterarManualValida()
    {
        var jobValido = await CriarJobAsync();
        await _service.SincronizarAsync(jobValido);
        await _service.DispararAgoraAsync(jobValido.IdJobAgendado);
        var manualValidaKey = (await _scheduler.GetTriggersOfJob(JobKeyFor(jobValido.IdJobAgendado)))
            .Single(item => item.Key.Group == JobConstants.ManualTriggerGroup)
            .Key;
        var manualValidaAntes = await _scheduler.GetTrigger(manualValidaKey);
        Assert.NotNull(manualValidaAntes);

        var jobExcluido = await CriarJobAsync();
        await _service.DispararAgoraAsync(jobExcluido.IdJobAgendado);
        var manualOrfaoKey = (await _scheduler.GetTriggersOfJob(JobKeyFor(jobExcluido.IdJobAgendado)))
            .Single(item => item.Key.Group == JobConstants.ManualTriggerGroup)
            .Key;
        await ExcluirJobAsync(jobExcluido.IdJobAgendado);

        var servico = CriarServicoComEspiao(out var espiao);
        var reparo = await servico.RepararAsync();

        var manualValidaDepois = await _scheduler.GetTrigger(manualValidaKey);
        Assert.NotNull(manualValidaDepois);
        Assert.Equal(manualValidaAntes.NextFireTimeUtc, manualValidaDepois.NextFireTimeUtc);
        Assert.Null(await _scheduler.GetTrigger(manualOrfaoKey));
        Assert.Null(await _scheduler.GetJobDetail(JobKeyFor(jobExcluido.IdJobAgendado)));
        Assert.Equal(1, espiao.Quantidade("UnscheduleJob"));
        Assert.Equal(1, espiao.Quantidade("DeleteJob"));
        Assert.Equal(2, reparo.RecursosOrfaosIdentificados);
        Assert.Equal(2, reparo.RecursosRemovidos);
        Assert.Contains(reparo.ItensLimpeza, item =>
            item.Tipo == "TriggerManualOrfao" &&
            item.Chave == manualOrfaoKey.ToString() &&
            item.Situacao == "Removido");
        Assert.Contains(reparo.ItensLimpeza, item =>
            item.Tipo == "JobDetailOrfao" &&
            item.Situacao == "Removido");
    }

    [Fact]
    public async Task RepararAsync_RecursoOrfaoComExecucaoAtiva_RegistraPendenciaSemRemover()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        var jobKey = JobKeyFor(job.IdJobAgendado);
        var triggerKey = TriggerKeyFor(job.IdJobAgendado);
        await ExcluirJobAsync(job.IdJobAgendado);

        var servico = CriarServicoComEspiao(out var espiao);
        espiao.FireInstancesParaConsulta = new[]
        {
            CriarFireInstance("fire-ativa", triggerKey, jobKey)
        };

        var reparo = await servico.RepararAsync();

        Assert.NotNull(await _scheduler.GetJobDetail(jobKey));
        Assert.NotNull(await _scheduler.GetTrigger(triggerKey));
        Assert.Equal(0, espiao.Total);
        Assert.Equal(2, reparo.RecursosOrfaosIdentificados);
        Assert.Equal(0, reparo.RecursosRemovidos);
        Assert.Equal(2, reparo.RecursosOrfaosPendentesPorExecucao);
        Assert.False(reparo.Sucesso);
        Assert.All(reparo.ItensLimpeza, item =>
        {
            Assert.Equal("PendenteExecucao", item.Situacao);
            Assert.True(item.ExecucaoAtiva);
        });
    }

    [Fact]
    public async Task RepararAsync_FalhaNaRemocao_RegistraFalhaEContinua()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        var orfaoA = CriarTriggerOrfao(999997, JobKeyFor(job.IdJobAgendado));
        var orfaoB = CriarTriggerOrfao(999998, JobKeyFor(job.IdJobAgendado));
        await _scheduler.ScheduleJob(orfaoA, new ScheduleJobOptions());
        await _scheduler.ScheduleJob(orfaoB, new ScheduleJobOptions());

        var servico = CriarServicoComEspiao(out var espiao);
        espiao.MetodoQueFalha = "UnscheduleJob";
        espiao.ChaveQueFalha = orfaoA.Key.ToString();

        var reparo = await servico.RepararAsync();

        Assert.NotNull(await _scheduler.GetTrigger(orfaoA.Key));
        Assert.Null(await _scheduler.GetTrigger(orfaoB.Key));
        Assert.Equal(1, reparo.FalhasNaLimpeza);
        Assert.Equal(1, reparo.RecursosRemovidos);
        Assert.False(reparo.Sucesso);
        Assert.Contains(reparo.ItensLimpeza, item =>
            item.Chave == orfaoA.Key.ToString() &&
            item.Situacao == "Falha");
        Assert.Contains(reparo.ItensLimpeza, item =>
            item.Chave == orfaoB.Key.ToString() &&
            item.Situacao == "Removido");
        Assert.Contains(
            _logger.Entries,
            entry => entry.Level == LogLevel.Error &&
                Equals(entry.Values["Tipo"], "TriggerRecorrenteOrfao"));
        Assert.DoesNotContain("segredo", _logger.Entries.Select(entry => entry.Message));
        Assert.DoesNotContain(
            "segredo",
            _logger.Entries.SelectMany(entry => entry.Values.Values).OfType<string>());
    }

    [Fact]
    public async Task RepararAsync_TriggerOrfaoComIdDoBanco_RemoveERecriaTriggerCorreta()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        var jobKey = JobKeyFor(job.IdJobAgendado);
        var triggerKey = TriggerKeyFor(job.IdJobAgendado);
        var jobOrfaoKey = JobKeyFor(999999);

        await _scheduler.UnscheduleJob(triggerKey);
        await _scheduler.AddJob(
            JobBuilder.Create<MovimentoPedidosJob>()
                .WithIdentity(jobOrfaoKey)
                .UsingJobData(JobConstants.IdJobAgendadoKey, 999999)
                .Build(),
            new AddJobOptions { StoreNonDurableWhileAwaitingScheduling = true });
        var triggerErrada = TriggerBuilder.Create()
            .WithIdentity(triggerKey)
            .ForJob(jobOrfaoKey)
            .UsingJobData(JobConstants.IdJobAgendadoKey, job.IdJobAgendado)
            .UsingJobData(JobConstants.OrigemKey, JobAgendadoOrigem.Agendado.ToString())
            .StartAt(DateTimeOffset.UtcNow.AddDays(1))
            .WithSchedule(SimpleScheduleBuilder.Create()
                .WithInterval(TimeSpan.FromMinutes(15))
                .RepeatForever())
            .Build();
        await _scheduler.ScheduleJob(triggerErrada, new ScheduleJobOptions());

        var servico = CriarServicoComEspiao(out var espiao);
        var reparo = await servico.RepararAsync();

        var triggerDepois = await _scheduler.GetTrigger(triggerKey);
        Assert.NotNull(triggerDepois);
        Assert.Equal(jobKey, triggerDepois.JobKey);
        Assert.Null(await _scheduler.GetJobDetail(jobOrfaoKey));
        Assert.Equal(1, espiao.Quantidade("UnscheduleJob"));
        Assert.Equal(1, espiao.Quantidade("DeleteJob"));
        Assert.Equal(1, espiao.Quantidade("ScheduleJob"));
        Assert.Contains(reparo.ItensLimpeza, item =>
            item.Tipo == "TriggerRecorrenteOrfao" &&
            item.Situacao == "Removido");
        Assert.Contains(Item(reparo, job.IdJobAgendado).Operacoes, operacao => operacao == "TriggerCriada");
    }

    [Fact]
    public async Task RepararAsync_JobOrfaoComTriggerDeOutroGrupo_PreservaJobETrigger()
    {
        var job = await CriarJobAsync();
        await _service.SincronizarAsync(job);
        var jobKey = JobKeyFor(job.IdJobAgendado);
        var triggerOrfaoKey = TriggerKeyFor(job.IdJobAgendado);
        var externoKey = new TriggerKey("externo-orfao", "outro-grupo");

        var externo = TriggerBuilder.Create()
            .WithIdentity(externoKey)
            .ForJob(jobKey)
            .StartAt(DateTimeOffset.UtcNow.AddDays(2))
            .WithSchedule(SimpleScheduleBuilder.Create()
                .WithInterval(TimeSpan.FromDays(1))
                .RepeatForever())
            .Build();
        await _scheduler.ScheduleJob(externo, new ScheduleJobOptions());
        var externoAntes = await _scheduler.GetTrigger(externoKey);
        Assert.NotNull(externoAntes);
        var proximoAntes = externoAntes.NextFireTimeUtc;

        await ExcluirJobAsync(job.IdJobAgendado);

        var servico = CriarServicoComEspiao(out var espiao);
        var reparo = await servico.RepararAsync();

        Assert.Null(await _scheduler.GetTrigger(triggerOrfaoKey));
        Assert.NotNull(await _scheduler.GetJobDetail(jobKey));
        var externoDepois = await _scheduler.GetTrigger(externoKey);
        Assert.NotNull(externoDepois);
        Assert.Equal(proximoAntes, externoDepois.NextFireTimeUtc);
        Assert.Equal("outro-grupo", externoDepois.Key.Group);
        Assert.Equal(1, espiao.Quantidade("UnscheduleJob"));
        Assert.Equal(0, espiao.Quantidade("DeleteJob"));
        Assert.Equal(2, reparo.RecursosOrfaosIdentificados);
        Assert.Equal(1, reparo.RecursosRemovidos);
        Assert.Equal(1, reparo.RecursosOrfaosPendentesDePreservacao);
        Assert.False(reparo.Sucesso);
        Assert.Contains(reparo.ItensLimpeza, item =>
            item.Tipo == "TriggerRecorrenteOrfao" &&
            item.Chave == triggerOrfaoKey.ToString() &&
            item.Situacao == "Removido");
        Assert.Contains(reparo.ItensLimpeza, item =>
            item.Tipo == "JobDetailOrfao" &&
            item.Chave == jobKey.ToString() &&
            item.Situacao == "PendentePreservacao" &&
            item.Motivo.Contains(externoKey.ToString(), StringComparison.Ordinal));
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
            _serializacao,
            _logger);

        var reparo = await servico.RepararAsync();

        Assert.Contains("Banco", reparo.ErrosConsultas);
        Assert.Empty(reparo.Itens);
        Assert.Empty(reparo.ItensLimpeza);
        Assert.Equal(0, reparo.JobsAnalisados);
        Assert.Equal(0, reparo.RecursosOrfaosIdentificados);
        Assert.Equal(0, reparo.RecursosRemovidos);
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

    [Fact]
    public async Task SalvarAsync_QuandoReparoEmAndamento_DeveAguardar()
    {
        await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);
        var agendado = CriarServicoAgendado(servico, servico);

        await AssertSerializadasAsync(
            () => servico.RepararAsync(),
            async () => { await agendado.SalvarAsync(NovoJob(), true); },
            espiao);
    }

    [Fact]
    public async Task ExcluirAsync_QuandoReparoEmAndamento_DeveAguardar()
    {
        var job = await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);
        var agendado = CriarServicoAgendado(servico, servico);

        await AssertSerializadasAsync(
            () => servico.RepararAsync(),
            async () => { await agendado.ExcluirAsync(job.IdJobAgendado); },
            espiao);
    }

    [Fact]
    public async Task AlternarAtivoAsync_QuandoReparoEmAndamento_DeveAguardar()
    {
        var job = await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);
        var agendado = CriarServicoAgendado(servico, servico);

        await AssertSerializadasAsync(
            () => servico.RepararAsync(),
            async () => { await agendado.AlternarAtivoAsync(job.IdJobAgendado, false); },
            espiao);
    }

    [Fact]
    public async Task DispararAgoraAsync_QuandoReparoEmAndamento_DeveAguardar()
    {
        var job = await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);

        await AssertSerializadasAsync(
            () => servico.RepararAsync(),
            () => servico.DispararAgoraAsync(job.IdJobAgendado),
            espiao);
    }

    [Fact]
    public async Task SincronizarTodosAsync_QuandoReparoEmAndamento_DeveAguardar()
    {
        await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);

        await AssertSerializadasAsync(
            () => servico.RepararAsync(),
            () => servico.SincronizarTodosAsync(),
            espiao);
    }

    [Fact]
    public async Task RemoverAsync_QuandoReparoEmAndamento_DeveAguardar()
    {
        var job = await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);

        await AssertSerializadasAsync(
            () => servico.RepararAsync(),
            () => servico.RemoverAsync(job.IdJobAgendado),
            espiao);

        Assert.Equal(1, espiao.Quantidade("UnscheduleJob"));
        Assert.Equal(1, espiao.Quantidade("DeleteJob"));
        var (possuiJob, triggers, _, _) = await CapturarEstadoAsync(job.IdJobAgendado);
        Assert.False(possuiJob);
        Assert.Equal(0, triggers);
    }

    [Fact]
    public async Task SincronizarAsync_QuandoReparoEmAndamento_DeveAguardar()
    {
        var job = await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);

        await AssertSerializadasAsync(
            () => servico.RepararAsync(),
            () => servico.SincronizarAsync(job),
            espiao);

        Assert.True(espiao.Quantidade("ScheduleJob") >= 1);
        var (possuiJob, triggers, estados, jobsBanco) = await CapturarEstadoAsync(job.IdJobAgendado);
        Assert.True(possuiJob);
        Assert.Equal(1, triggers);
        Assert.Contains("Normal", estados);
        Assert.Equal(1, jobsBanco);
    }

    [Fact]
    public async Task DiagnosticarAsync_QuandoMutacaoEmAndamento_DeveAguardar()
    {
        var job = await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);

        await AssertDiagnosticoAguardaOperacaoAsync(
            () => servico.SincronizarAsync(job),
            servico,
            espiao,
            _logger);
    }

    [Fact]
    public async Task ObterAgendamentosAsync_QuandoMutacaoEmAndamento_DeveAguardarEObservarEstadoFinal()
    {
        var job = await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);
        using var porta = new ManualResetEventSlim(false);
        espiao.Porta = porta;
        Task? mutacao = null;
        Task<IReadOnlyDictionary<int, JobAgendamentoInfo>>? leitura = null;

        try
        {
            mutacao = Task.Run(() => servico.SincronizarAsync(job));
            await espiao.MutacaoIniciada.Task.WaitAsync(TempoLimite);

            var leituraInvocada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            leitura = Task.Run(() =>
            {
                var tarefa = servico.ObterAgendamentosAsync(new[] { job.IdJobAgendado });
                leituraInvocada.TrySetResult();
                return tarefa;
            });
            await leituraInvocada.Task.WaitAsync(TempoLimite);

            Assert.False(leitura.IsCompleted);
            Assert.Equal(1, espiao.MaximoMutacoesConcorrentes);

            porta.Set();
            var agendamentos = await leitura.WaitAsync(TempoLimite);
            await mutacao.WaitAsync(TempoLimite);

            var item = Assert.Single(agendamentos);
            Assert.Equal(job.IdJobAgendado, item.Key);
            Assert.True(item.Value.PossuiTrigger);
            Assert.Equal("Agendado", item.Value.Estado);
        }
        finally
        {
            porta.Set();
            var tarefas = new List<Task>();
            if (mutacao != null)
            {
                tarefas.Add(mutacao);
            }

            if (leitura != null)
            {
                tarefas.Add(leitura);
            }

            await Task.WhenAll(tarefas).WaitAsync(TempoLimite);
        }
    }

    [Fact]
    public async Task RepararAsync_Concorrente_DeveEvitarMutacoesSimultaneas()
    {
        await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);
        using var porta = new ManualResetEventSlim(false);
        espiao.Porta = porta;
        Task<JobSchedulerReparo>? primeiro = null;
        Task<JobSchedulerReparo>? segundo = null;

        try
        {
            primeiro = Task.Run(() => servico.RepararAsync());
            await espiao.MutacaoIniciada.Task.WaitAsync(TempoLimite);

            var segundaInvocada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            segundo = Task.Run(() =>
            {
                var tarefa = servico.RepararAsync();
                segundaInvocada.TrySetResult();
                return tarefa;
            });
            await segundaInvocada.Task.WaitAsync(TempoLimite);

            Assert.Equal(1, espiao.Total);
            Assert.Equal(1, espiao.MaximoMutacoesConcorrentes);

            porta.Set();
            var resultadoPrimeiro = await primeiro.WaitAsync(TempoLimite);
            var resultadoSegundo = await segundo.WaitAsync(TempoLimite);

            Assert.True(resultadoPrimeiro.Sucesso);
            Assert.True(resultadoSegundo.Sucesso);
            Assert.Equal(1, espiao.MaximoMutacoesConcorrentes);
            Assert.Equal(1, espiao.Quantidade("AddJob"));
            Assert.Equal(1, espiao.Quantidade("ScheduleJob"));
        }
        finally
        {
            porta.Set();
            var tarefas = new List<Task>();
            if (primeiro != null)
            {
                tarefas.Add(primeiro);
            }

            if (segundo != null)
            {
                tarefas.Add(segundo);
            }

            await Task.WhenAll(tarefas).WaitAsync(TempoLimite);
        }
    }

    [Fact]
    public async Task SincronizarAsync_QuandoOperacaoFalha_DeveLiberarGate()
    {
        var job = await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);
        espiao.MetodoQueFalha = "ScheduleJob";

        await Assert.ThrowsAsync<InvalidOperationException>(() => servico.SincronizarAsync(job));

        using var posse = await _serializacao.EnterAsync().WaitAsync(TempoLimite);
    }

    [Fact]
    public async Task DiagnosticarAsync_QuandoCanceladoEnquantoAguarda_DeveLiberarGate()
    {
        using var posse = await _serializacao.EnterAsync();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _service.DiagnosticarAsync(cancellation.Token));

        posse.Dispose();
        using var novaPosse = await _serializacao.EnterAsync().WaitAsync(TempoLimite);
    }

    [Fact]
    public async Task EnterAsync_ComEsperaFilaECancelamento_DeveLiberarSeguinte()
    {
        using var serializacao = new JobSchedulerSerialization();
        using var posse = await serializacao.EnterAsync();
        using var cancellation = new CancellationTokenSource();
        var primeiro = serializacao.EnterAsync(cancellation.Token);
        var segundo = serializacao.EnterAsync();

        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => primeiro.WaitAsync(TempoLimite));

        posse.Dispose();
        using var posseSegundo = await segundo.WaitAsync(TempoLimite);
    }

    [Fact]
    public async Task SalvarAsync_QuandoOutraEscritaEmAndamento_DeveSerializar()
    {
        var servico = CriarServicoComEspiao(out var espiao);
        var agendado = CriarServicoAgendado(servico, servico);

        await AssertSerializadasAsync(
            async () => { await agendado.SalvarAsync(NovoJob(), true); },
            async () => { await agendado.SalvarAsync(NovoJob(), true); },
            espiao);
    }

    [Fact]
    public async Task AlternarAtivoAsync_QuandoExclusaoEmAndamento_DeveAguardar()
    {
        var jobExcluir = await CriarJobAsync();
        var jobAlternar = await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);
        var agendado = CriarServicoAgendado(servico, servico);

        await AssertSerializadasAsync(
            async () => { await agendado.ExcluirAsync(jobExcluir.IdJobAgendado); },
            async () => { await agendado.AlternarAtivoAsync(jobAlternar.IdJobAgendado, false); },
            espiao);
    }

    [Fact]
    public async Task SalvarAsync_QuandoEmAndamento_DeveBloquearRepararAsync()
    {
        var servico = CriarServicoComEspiao(out var espiao);
        var agendado = CriarServicoAgendado(servico, servico);

        await AssertReparoAguardaOperacaoAsync(
            async () => { await agendado.SalvarAsync(NovoJob(), true); },
            () => servico.RepararAsync(),
            espiao,
            _logger);
    }

    [Fact]
    public async Task ExcluirAsync_QuandoEmAndamento_DeveBloquearRepararAsync()
    {
        var job = await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);
        var agendado = CriarServicoAgendado(servico, servico);

        await AssertReparoAguardaOperacaoAsync(
            async () => { await agendado.ExcluirAsync(job.IdJobAgendado); },
            () => servico.RepararAsync(),
            espiao,
            _logger);
    }

    [Fact]
    public async Task AlternarAtivoAsync_QuandoEmAndamento_DeveBloquearRepararAsync()
    {
        var job = await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);
        var agendado = CriarServicoAgendado(servico, servico);

        await AssertReparoAguardaOperacaoAsync(
            async () => { await agendado.AlternarAtivoAsync(job.IdJobAgendado, false); },
            () => servico.RepararAsync(),
            espiao,
            _logger);
    }

    [Fact]
    public async Task DispararAgoraAsync_QuandoEmAndamento_DeveBloquearRepararAsync()
    {
        var job = await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);

        await AssertReparoAguardaOperacaoAsync(
            () => servico.DispararAgoraAsync(job.IdJobAgendado),
            () => servico.RepararAsync(),
            espiao,
            _logger);
    }

    [Fact]
    public async Task SincronizarTodosAsync_QuandoEmAndamento_DeveBloquearRepararAsync()
    {
        await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);

        await AssertReparoAguardaOperacaoAsync(
            () => servico.SincronizarTodosAsync(),
            () => servico.RepararAsync(),
            espiao,
            _logger);
    }

    [Fact]
    public async Task DiagnosticarAsync_QuandoReparoEmAndamento_DeveAguardar()
    {
        await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);
        using var porta = new ManualResetEventSlim(false);
        espiao.Porta = porta;

        Task<JobSchedulerReparo>? reparo = null;
        Task<JobSchedulerDiagnostico>? diagnostico = null;

        try
        {
            reparo = Task.Run(() => servico.RepararAsync());
            await espiao.MutacaoIniciada.Task.WaitAsync(TempoLimite);

            var diagnosticoInvocado = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            diagnostico = Task.Run(() =>
            {
                var tarefa = servico.DiagnosticarAsync();
                diagnosticoInvocado.TrySetResult();
                return tarefa;
            });
            await diagnosticoInvocado.Task.WaitAsync(TempoLimite);

            Assert.DoesNotContain(
                _logger.Entries,
                entry => entry.Message.StartsWith("Diagnóstico de agendamentos iniciado.", StringComparison.Ordinal));

            porta.Set();
            var resultado = await diagnostico.WaitAsync(TempoLimite);
            var reparoResultado = await reparo.WaitAsync(TempoLimite);

            Assert.True(reparoResultado.Sucesso);
            Assert.Empty(resultado.ErrosConsultas);
            Assert.Contains(
                _logger.Entries,
                entry => entry.Message.StartsWith("Diagnóstico de agendamentos iniciado.", StringComparison.Ordinal));
        }
        finally
        {
            porta.Set();
            var tarefas = new List<Task>();
            if (reparo != null)
            {
                tarefas.Add(reparo);
            }

            if (diagnostico != null)
            {
                tarefas.Add(diagnostico);
            }

            await Task.WhenAll(tarefas).WaitAsync(TempoLimite);
        }
    }

    [Fact]
    public async Task EnterAsync_QuandoCancelado_DeveLiberarOperacaoSeguinte()
    {
        using var serializacao = new JobSchedulerSerialization();
        using var cancellation = new CancellationTokenSource();
        using var posse = await serializacao.EnterAsync();

        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => serializacao.EnterAsync(cancellation.Token));

        posse.Dispose();
        posse.Dispose();
        using var novaPosse = await serializacao.EnterAsync();
    }

    [Fact]
    public async Task RepararAsync_QuandoOperacaoFalha_DeveLiberarGate()
    {
        await CriarJobAsync();
        var servico = CriarServicoComEspiao(out var espiao);
        espiao.MetodoQueFalha = "ScheduleJob";

        var reparo = await servico.RepararAsync();

        Assert.True(reparo.FalhasPorItem > 0);
        using var posse = await _serializacao.EnterAsync();
    }

    private static JobAgendadoModel NovoJob() => new()
    {
        Nome = $"Job {Guid.NewGuid():N}",
        Email = "londripaper@example.com",
        Frequencia = JobAgendadoFrequencia.Diaria,
        HoraDiaria = new TimeSpan(9, 0, 0),
        Ativo = true,
        EnviarSemMovimentacao = true
    };

    private JobAgendadoService CriarServicoAgendado(
        IJobSchedulerOperacoesInternas scheduler,
        IJobSchedulerConsulta consulta) =>
        new(
            _database.Factory,
            new JobAgendadoValidator(),
            scheduler,
            consulta,
            _serializacao,
            new TestAppClock(),
            new TestLogger<JobAgendadoService>());

    private static async Task AssertDiagnosticoAguardaOperacaoAsync(
        Func<Task> operacaoInicial,
        QuartzJobSchedulerService servico,
        SchedulerMutationSpy espiao,
        TestLogger<QuartzJobSchedulerService> logger)
    {
        using var porta = new ManualResetEventSlim(false);
        espiao.Porta = porta;

        Task? mutacao = null;
        Task<JobSchedulerDiagnostico>? diagnostico = null;

        try
        {
            mutacao = Task.Run(operacaoInicial);
            await espiao.MutacaoIniciada.Task.WaitAsync(TempoLimite);

            var diagnosticoInvocado = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            diagnostico = Task.Run(() =>
            {
                var tarefa = servico.DiagnosticarAsync();
                diagnosticoInvocado.TrySetResult();
                return tarefa;
            });
            await diagnosticoInvocado.Task.WaitAsync(TempoLimite);

            Assert.DoesNotContain(
                logger.Entries,
                entry => entry.Message.StartsWith("Diagnóstico de agendamentos iniciado.", StringComparison.Ordinal));
            Assert.Equal(1, espiao.MaximoMutacoesConcorrentes);

            porta.Set();
            var resultado = await diagnostico.WaitAsync(TempoLimite);
            await mutacao.WaitAsync(TempoLimite);

            Assert.Empty(resultado.ErrosConsultas);
            Assert.Contains(
                logger.Entries,
                entry => entry.Message.StartsWith("Diagnóstico de agendamentos iniciado.", StringComparison.Ordinal));
        }
        finally
        {
            porta.Set();
            var tarefas = new List<Task>();
            if (mutacao != null)
            {
                tarefas.Add(mutacao);
            }

            if (diagnostico != null)
            {
                tarefas.Add(diagnostico);
            }

            await Task.WhenAll(tarefas).WaitAsync(TempoLimite);
        }
    }

    private static async Task AssertReparoAguardaOperacaoAsync(
        Func<Task> operacaoInicial,
        Func<Task<JobSchedulerReparo>> reparo,
        SchedulerMutationSpy espiao,
        TestLogger<QuartzJobSchedulerService> logger)
    {
        using var porta = new ManualResetEventSlim(false);
        espiao.Porta = porta;

        Task? tarefaInicial = null;
        Task<JobSchedulerReparo>? tarefaReparo = null;

        try
        {
            tarefaInicial = Task.Run(operacaoInicial);
            await espiao.MutacaoIniciada.Task.WaitAsync(TempoLimite);

            var reparoInvocado = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tarefaReparo = Task.Run(() =>
            {
                var tarefa = reparo();
                reparoInvocado.TrySetResult();
                return tarefa;
            });
            await reparoInvocado.Task.WaitAsync(TempoLimite);

            Assert.Equal(1, espiao.Total);
            Assert.Equal(1, espiao.MaximoMutacoesConcorrentes);
            Assert.DoesNotContain(
                logger.Entries,
                entry => entry.Message.StartsWith("Reconciliação de agendamentos iniciada.", StringComparison.Ordinal));

            porta.Set();
            var resultado = await tarefaReparo.WaitAsync(TempoLimite);
            await tarefaInicial.WaitAsync(TempoLimite);

            Assert.True(resultado.Sucesso);
            Assert.Equal(1, espiao.MaximoMutacoesConcorrentes);
            Assert.Contains(
                logger.Entries,
                entry => entry.Message.StartsWith("Reconciliação de agendamentos iniciada.", StringComparison.Ordinal));
        }
        finally
        {
            porta.Set();
            var tarefas = new List<Task>();
            if (tarefaInicial != null)
            {
                tarefas.Add(tarefaInicial);
            }

            if (tarefaReparo != null)
            {
                tarefas.Add(tarefaReparo);
            }

            await Task.WhenAll(tarefas).WaitAsync(TempoLimite);
        }
    }

    private static async Task AssertSerializadasAsync(
        Func<Task> primeira,
        Func<Task> segunda,
        SchedulerMutationSpy espiao)
    {
        using var porta = new ManualResetEventSlim(false);
        espiao.Porta = porta;

        var tarefaPrimeira = Task.Run(primeira);
        await espiao.MutacaoIniciada.Task.WaitAsync(TempoLimite);

        var segundaInvocada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tarefaSegunda = Task.Run(() =>
        {
            var tarefa = segunda();
            segundaInvocada.TrySetResult();
            return tarefa;
        });
        await segundaInvocada.Task.WaitAsync(TempoLimite);

        porta.Set();
        await Task.WhenAll(tarefaPrimeira, tarefaSegunda).WaitAsync(TempoLimite);
        Assert.Equal(1, espiao.MaximoMutacoesConcorrentes);
    }

    private sealed class JobBlocante : IJob
    {
        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;
    }

    private sealed class FabricaPersistenciaFalha : IDbContextFactory<PaperFlowContext>
    {
        public PaperFlowContext CreateDbContext() =>
            throw new InvalidOperationException("Falha secreta=123");

        public Task<PaperFlowContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Falha secreta=123");
    }
}
