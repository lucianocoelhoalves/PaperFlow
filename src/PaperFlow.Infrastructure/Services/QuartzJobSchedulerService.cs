using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PaperFlow.Models;
using PaperFlow.Observability;
using PaperFlow.Services.Enums;
using Quartz;

namespace PaperFlow.Services;

public sealed class QuartzJobSchedulerService : IJobSchedulerService
{
    private const int PaginaTamanho = 200;

    private readonly IScheduler _scheduler;
    private readonly IDbContextFactory<PaperFlowContext> _factory;
    private readonly ILogger<QuartzJobSchedulerService> _logger;

    public QuartzJobSchedulerService(
        IScheduler scheduler,
        IDbContextFactory<PaperFlowContext> factory,
        ILogger<QuartzJobSchedulerService> logger)
    {
        _scheduler = scheduler;
        _factory = factory;
        _logger = logger;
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

    public async Task<JobSchedulerDiagnostico> DiagnosticarAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "Diagnóstico de agendamentos iniciado. Os dados refletem um snapshot sem garantia de consistência temporal; nenhuma alteração será realizada.");

        var erros = new List<string>();

        var jobs = await ExecutarConsultaAsync(
            "Banco",
            () => ConsultarJobsBancoAsync(cancellationToken),
            erros);

        var jobHeaders = await ExecutarConsultaAsync(
            "Quartz.JobDetails",
            () => ConsultarJobHeadersAsync(cancellationToken),
            erros);

        var jobDetails = await ExecutarConsultaAsync(
            "Quartz.JobDetails",
            () => ConsultarJobDetailsAsync(jobHeaders, cancellationToken),
            erros);

        var triggersRecorrentesHeaders = await ExecutarConsultaAsync(
            "Quartz.TriggersRecorrentes",
            () => ConsultarTriggerHeadersAsync(JobConstants.TriggerGroup, cancellationToken),
            erros);

        var triggersRecorrentes = await ExecutarConsultaAsync(
            "Quartz.TriggersRecorrentes",
            () => ConsultarTriggersAsync(triggersRecorrentesHeaders, cancellationToken),
            erros);

        var triggersManuaisHeaders = await ExecutarConsultaAsync(
            "Quartz.TriggersManuais",
            () => ConsultarTriggerHeadersAsync(JobConstants.ManualTriggerGroup, cancellationToken),
            erros);

        var triggersManuais = await ExecutarConsultaAsync(
            "Quartz.TriggersManuais",
            () => ConsultarTriggersAsync(triggersManuaisHeaders, cancellationToken),
            erros);

        var fireInstances = await ExecutarConsultaAsync(
            "Quartz.FireInstances",
            () => ConsultarFireInstancesAtivasAsync(cancellationToken),
            erros);

        var podeClassificar = erros.Count == 0;
        var divergencias = podeClassificar
            ? ClassificarDivergencias(
                jobs,
                jobDetails,
                triggersRecorrentesHeaders,
                triggersRecorrentes,
                triggersManuais,
                fireInstances)
            : new List<DivergenciaAgendamento>();

        var manuais = podeClassificar
            ? ClassificarTriggersManuais(jobs, triggersManuais, fireInstances)
            : new List<TriggerManualDiagnostico>();

        var diagnostico = new JobSchedulerDiagnostico
        {
            JobsBanco = jobs.Count,
            JobDetailsPaperFlow = jobHeaders.Count,
            TriggersRecorrentes = triggersRecorrentesHeaders.Count,
            TriggersManuais = triggersManuaisHeaders.Count,
            FireInstancesAtivas = fireInstances.Count,
            Divergencias = divergencias,
            TriggersManuaisDetalhes = manuais,
            ErrosConsultas = erros
        };

        foreach (var divergencia in diagnostico.Divergencias)
        {
            _logger.LogWarning(
                "Divergência de agendamento identificada. Categoria={Categoria}; IdJobAgendado={IdJobAgendado}; JobKey={JobKey}; TriggerKey={TriggerKey}; ExecucaoAtiva={ExecucaoAtiva}",
                divergencia.Categoria,
                divergencia.IdJobAgendado,
                divergencia.JobKey,
                divergencia.TriggerKey,
                divergencia.ExecucaoAtiva);
        }

        _logger.LogInformation(
            "Diagnóstico de agendamentos concluído. JobsBanco={JobsBanco}; JobDetailsPaperFlow={JobDetailsPaperFlow}; TriggersRecorrentes={TriggersRecorrentes}; TriggersManuais={TriggersManuais}; FireInstancesAtivas={FireInstancesAtivas}; Divergencias={Divergencias}; PorCategoria={PorCategoria}; ErrosConsultas={ErrosConsultas}; ClassificacaoRealizada={ClassificacaoRealizada}",
            diagnostico.JobsBanco,
            diagnostico.JobDetailsPaperFlow,
            diagnostico.TriggersRecorrentes,
            diagnostico.TriggersManuais,
            diagnostico.FireInstancesAtivas,
            diagnostico.Divergencias.Count,
            string.Join(";", diagnostico.DivergenciasPorCategoria.Select(item => $"{item.Key}={item.Value}")),
            string.Join(";", diagnostico.ErrosConsultas),
            podeClassificar);

        return diagnostico;
    }

    private async Task<List<T>> ExecutarConsultaAsync<T>(
        string origem,
        Func<Task<List<T>>> consulta,
        ICollection<string> erros)
    {
        try
        {
            return await consulta();
        }
        catch (Exception ex)
        {
            var campos = ExceptionLogging.ObterCampos(ex);
            _logger.LogError(
                "Falha na consulta do diagnóstico de agendamentos. Origem={Origem}; ExceptionType={ExceptionType}; DatabaseExceptionType={DatabaseExceptionType}; SqlState={SqlState}",
                origem,
                campos.ExceptionType,
                campos.DatabaseExceptionType,
                campos.SqlState);
            erros.Add(origem);
            return new List<T>();
        }
    }

    private async Task<List<JobAgendadoModel>> ConsultarJobsBancoAsync(CancellationToken cancellationToken)
    {
        await using var context = await _factory.CreateDbContextAsync(cancellationToken);
        return await context.JobsAgendados.AsNoTracking().ToListAsync(cancellationToken);
    }

    private async Task<List<JobHeader>> ConsultarJobHeadersAsync(CancellationToken cancellationToken) =>
        await ConsultarPaginadoAsync(async skip =>
        {
            var pagina = await _scheduler.QueryJobs(new JobQuery
            {
                Group = GroupMatcher<JobKey>.GroupEquals(JobConstants.JobGroup),
                Skip = skip,
                Take = PaginaTamanho
            }, cancellationToken);
            return (pagina.Items, pagina.HasMore);
        });

    private async Task<List<IJobDetail>> ConsultarJobDetailsAsync(
        IReadOnlyList<JobHeader> headers,
        CancellationToken cancellationToken)
    {
        if (headers.Count == 0)
        {
            return new List<IJobDetail>();
        }

        return await _scheduler.GetJobDetails(headers.Select(item => item.Key).ToList(), cancellationToken);
    }

    private async Task<List<TriggerHeader>> ConsultarTriggerHeadersAsync(
        string grupo,
        CancellationToken cancellationToken) =>
        await ConsultarPaginadoAsync(async skip =>
        {
            var pagina = await _scheduler.QueryTriggers(new TriggerQuery
            {
                Group = GroupMatcher<TriggerKey>.GroupEquals(grupo),
                Skip = skip,
                Take = PaginaTamanho
            }, cancellationToken);
            return (pagina.Items, pagina.HasMore);
        });

    private async Task<List<ITrigger>> ConsultarTriggersAsync(
        IReadOnlyList<TriggerHeader> headers,
        CancellationToken cancellationToken)
    {
        if (headers.Count == 0)
        {
            return new List<ITrigger>();
        }

        return await _scheduler.GetTriggers(headers.Select(item => item.Key).ToList(), cancellationToken);
    }

    private async Task<List<FireInstance>> ConsultarFireInstancesAtivasAsync(CancellationToken cancellationToken)
    {
        var resultados = new List<FireInstance>();

        foreach (var grupo in new[] { JobConstants.TriggerGroup, JobConstants.ManualTriggerGroup })
        {
            resultados.AddRange(await ConsultarPaginadoAsync<FireInstance>(async skip =>
            {
                var pagina = await _scheduler.QueryFireInstances(new FireInstanceQuery
                {
                    TriggerGroup = GroupMatcher<TriggerKey>.GroupEquals(grupo),
                    State = null,
                    Skip = skip,
                    Take = PaginaTamanho
                }, cancellationToken);

                var ativas = pagina.Items
                    .Where(item => item.State is FireInstanceState.Acquired or FireInstanceState.Executing)
                    .ToList();
                return (ativas, pagina.HasMore);
            }));
        }

        return resultados;
    }

    private static async Task<List<T>> ConsultarPaginadoAsync<T>(
        Func<int, Task<(IReadOnlyList<T> Itens, bool TemMais)>> consultaPagina)
    {
        var resultados = new List<T>();
        var skip = 0;

        while (true)
        {
            var (itens, temMais) = await consultaPagina(skip);
            resultados.AddRange(itens);

            if (!temMais)
            {
                return resultados;
            }

            skip += PaginaTamanho;
        }
    }

    private static List<DivergenciaAgendamento> ClassificarDivergencias(
        IReadOnlyList<JobAgendadoModel> jobs,
        IReadOnlyList<IJobDetail> jobDetails,
        IReadOnlyList<TriggerHeader> triggersRecorrentesHeaders,
        IReadOnlyList<ITrigger> triggersRecorrentes,
        IReadOnlyList<ITrigger> triggersManuais,
        IReadOnlyList<FireInstance> fireInstances)
    {
        var divergencias = new List<DivergenciaAgendamento>();
        var idsBanco = jobs.Select(job => job.IdJobAgendado).ToHashSet();
        var detalhesPorChave = jobDetails
            .Where(item => item?.Key != null)
            .GroupBy(item => item.Key)
            .ToDictionary(groupo => groupo.Key, groupo => groupo.First());
        var headersPorChave = triggersRecorrentesHeaders
            .Where(item => item?.Key != null)
            .GroupBy(item => item.Key)
            .ToDictionary(groupo => groupo.Key, groupo => groupo.First());
        var recorrentesPorChave = triggersRecorrentes
            .Where(item => item?.Key != null)
            .GroupBy(item => item.Key)
            .ToDictionary(groupo => groupo.Key, groupo => groupo.First());

        foreach (var job in jobs)
        {
            var jobKey = CriarJobKey(job.IdJobAgendado);
            var triggerKey = CriarTriggerKey(job.IdJobAgendado);
            var possuiJob = detalhesPorChave.ContainsKey(jobKey);
            var possuiTrigger = recorrentesPorChave.TryGetValue(triggerKey, out var trigger);

            if (!possuiJob)
            {
                AdicionarDivergencia(divergencias, "JobAusenteQuartz", job.IdJobAgendado, jobKey, null, fireInstances);
            }

            if (job.Ativo && !possuiTrigger)
            {
                AdicionarDivergencia(divergencias, "TriggerRecorrenteAusente", job.IdJobAgendado, null, triggerKey, fireInstances);
            }

            var configuracaoDivergente = possuiJob &&
                ConfiguracaoJobDivergente(detalhesPorChave[jobKey], CriarJobDetail(job.IdJobAgendado));

            if (possuiTrigger)
            {
                ITrigger esperado = null;
                try
                {
                    esperado = CriarTrigger(job, jobKey, triggerKey);
                }
                catch (Exception)
                {
                    configuracaoDivergente = true;
                }

                if (configuracaoDivergente || ConfiguracaoTriggerDivergente(trigger, esperado))
                {
                    configuracaoDivergente = true;
                }

                var estado = headersPorChave[triggerKey].State;
                if (job.Ativo ? estado == TriggerState.Paused : estado != TriggerState.Paused)
                {
                    AdicionarDivergencia(divergencias, "EstadoDivergente", job.IdJobAgendado, jobKey, triggerKey, fireInstances);
                }
            }

            if (configuracaoDivergente)
            {
                AdicionarDivergencia(divergencias, "ConfiguracaoDivergente", job.IdJobAgendado, jobKey, triggerKey, fireInstances);
            }
        }

        foreach (var detail in detalhesPorChave.Values)
        {
            var id = ObterIdPorNome(detail.Key.Name);
            if (!id.HasValue || !idsBanco.Contains(id.Value))
            {
                AdicionarDivergencia(divergencias, "JobOrfao", id, detail.Key, null, fireInstances);
            }
        }

        foreach (var trigger in recorrentesPorChave.Values)
        {
            var id = ObterIdPorNome(trigger.Key.Name);
            var jobKeyEsperado = id.HasValue ? CriarJobKey(id.Value) : null;
            var jobVinculadoValido = trigger.JobKey != null &&
                jobKeyEsperado != null &&
                trigger.JobKey.Equals(jobKeyEsperado) &&
                detalhesPorChave.ContainsKey(trigger.JobKey);

            if (!id.HasValue || !idsBanco.Contains(id.Value) || !jobVinculadoValido)
            {
                AdicionarDivergencia(divergencias, "TriggerRecorrenteOrfao", id, trigger.JobKey, trigger.Key, fireInstances);
            }
        }

        foreach (var trigger in triggersManuais.Where(item => item?.Key != null))
        {
            var id = ObterIdTrigger(trigger);
            if (!id.HasValue || !idsBanco.Contains(id.Value))
            {
                AdicionarDivergencia(divergencias, "TriggerManualOrfao", id, trigger.JobKey, trigger.Key, fireInstances);
            }
        }

        return divergencias;
    }

    private static List<TriggerManualDiagnostico> ClassificarTriggersManuais(
        IReadOnlyList<JobAgendadoModel> jobs,
        IReadOnlyList<ITrigger> triggersManuais,
        IReadOnlyList<FireInstance> fireInstances)
    {
        var idsBanco = jobs.Select(job => job.IdJobAgendado).ToHashSet();

        return triggersManuais
            .Where(item => item?.Key != null)
            .Select(trigger =>
            {
                var id = ObterIdTrigger(trigger);
                return new TriggerManualDiagnostico(
                    trigger.Key.ToString(),
                    trigger.JobKey?.ToString() ?? string.Empty,
                    id,
                    id.HasValue && idsBanco.Contains(id.Value),
                    TemExecucaoAtiva(fireInstances, trigger.JobKey, trigger.Key));
            })
            .ToList();
    }

    private static void AdicionarDivergencia(
        ICollection<DivergenciaAgendamento> divergencias,
        string categoria,
        int? idJobAgendado,
        JobKey jobKey,
        TriggerKey triggerKey,
        IReadOnlyList<FireInstance> fireInstances)
    {
        divergencias.Add(new DivergenciaAgendamento(
            categoria,
            idJobAgendado,
            jobKey?.ToString() ?? string.Empty,
            triggerKey?.ToString() ?? string.Empty,
            TemExecucaoAtiva(fireInstances, jobKey, triggerKey)));
    }

    private static bool TemExecucaoAtiva(
        IReadOnlyList<FireInstance> fireInstances,
        JobKey jobKey,
        TriggerKey triggerKey) =>
        fireInstances.Any(item =>
            (item.State == FireInstanceState.Acquired || item.State == FireInstanceState.Executing) &&
            ((triggerKey != null && item.TriggerKey != null && item.TriggerKey.Equals(triggerKey)) ||
             (jobKey != null && item.JobKey != null && item.JobKey.Equals(jobKey))));

    private static bool ConfiguracaoJobDivergente(IJobDetail atual, IJobDetail esperado) =>
        !atual.Key.Equals(esperado.Key) ||
        atual.JobType != esperado.JobType ||
        atual.ConcurrentExecutionDisallowed != esperado.ConcurrentExecutionDisallowed ||
        atual.Durable != esperado.Durable ||
        atual.JobDataMap.GetInt(JobConstants.IdJobAgendadoKey) !=
        esperado.JobDataMap.GetInt(JobConstants.IdJobAgendadoKey);

    private static bool ConfiguracaoTriggerDivergente(ITrigger atual, ITrigger esperado)
    {
        if (atual == null || esperado == null)
        {
            return true;
        }

        if (!atual.Key.Equals(esperado.Key) ||
            atual.JobKey == null ||
            esperado.JobKey == null ||
            !atual.JobKey.Equals(esperado.JobKey) ||
            atual.JobDataMap.GetInt(JobConstants.IdJobAgendadoKey) !=
            esperado.JobDataMap.GetInt(JobConstants.IdJobAgendadoKey) ||
            !string.Equals(
                atual.JobDataMap.GetString(JobConstants.OrigemKey),
                JobAgendadoOrigem.Agendado.ToString(),
                StringComparison.Ordinal))
        {
            return true;
        }

        return (atual, esperado) switch
        {
            (ICalendarIntervalTrigger atualCalendario, ICalendarIntervalTrigger esperadoCalendario) =>
                atualCalendario.RepeatInterval != esperadoCalendario.RepeatInterval ||
                atualCalendario.RepeatIntervalUnit != esperadoCalendario.RepeatIntervalUnit ||
                HoraLocal(atualCalendario.StartTimeUtc) != HoraLocal(esperadoCalendario.StartTimeUtc),
            (ICronTrigger atualCron, ICronTrigger esperadoCron) =>
                !string.Equals(
                    atualCron.CronExpressionString,
                    esperadoCron.CronExpressionString,
                    StringComparison.Ordinal) ||
                !string.Equals(atualCron.TimeZone?.Id, esperadoCron.TimeZone?.Id, StringComparison.Ordinal),
            (ISimpleTrigger atualSimples, ISimpleTrigger esperadoSimples) =>
                atualSimples.RepeatInterval != esperadoSimples.RepeatInterval ||
                atualSimples.RepeatCount != esperadoSimples.RepeatCount,
            _ => true
        };
    }

    private static TimeSpan HoraLocal(DateTimeOffset? valor)
    {
        if (!valor.HasValue)
        {
            return TimeSpan.Zero;
        }

        var local = TimeZoneInfo.ConvertTime(valor.Value, TimeZoneInfo.Local);
        return new TimeSpan(local.Hour, local.Minute, 0);
    }

    private static int? ObterIdPorNome(string nome)
    {
        if (string.IsNullOrEmpty(nome))
        {
            return null;
        }

        var prefixo = JobConstants.JobNamePrefix;
        return nome.StartsWith(prefixo, StringComparison.Ordinal) &&
            int.TryParse(nome[prefixo.Length..], out var id)
                ? id
                : null;
    }

    private static int? ObterIdTrigger(ITrigger trigger)
    {
        var peloNome = ObterIdPorNome(trigger.Key.Name);
        if (peloNome.HasValue)
        {
            return peloNome;
        }

        var peloMapa = trigger.JobDataMap.GetInt(JobConstants.IdJobAgendadoKey);
        return peloMapa > 0 ? peloMapa : null;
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
