using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PaperFlow.Models;
using PaperFlow.Observability;
using PaperFlow.Services.Enums;
using Quartz;

namespace PaperFlow.Services;

public sealed class QuartzJobSchedulerService :
    IJobSchedulerService,
    IJobSchedulerConsulta,
    IJobSchedulerDispatch,
    IJobSchedulerManutencao,
    IJobSchedulerOperacoesInternas
{
    private const int PaginaTamanho = 200;

    private sealed record DadosAgendamento(
        IReadOnlyList<JobAgendadoModel> Jobs,
        IReadOnlyList<JobHeader> JobHeaders,
        IReadOnlyList<IJobDetail> JobDetails,
        IReadOnlyList<TriggerHeader> TriggersRecorrentesHeaders,
        IReadOnlyList<ITrigger> TriggersRecorrentes,
        IReadOnlyList<TriggerHeader> TriggersManuaisHeaders,
        IReadOnlyList<ITrigger> TriggersManuais,
        IReadOnlyList<FireInstance> FireInstances,
        IReadOnlyList<string> Erros);

    private readonly IScheduler _scheduler;
    private readonly IDbContextFactory<PaperFlowContext> _factory;
    private readonly JobSchedulerSerialization _serializacao;
    private readonly ILogger<QuartzJobSchedulerService> _logger;

    public QuartzJobSchedulerService(
        IScheduler scheduler,
        IDbContextFactory<PaperFlowContext> factory,
        JobSchedulerSerialization serializacao,
        ILogger<QuartzJobSchedulerService> logger)
    {
        _scheduler = scheduler;
        _factory = factory;
        _serializacao = serializacao;
        _logger = logger;
    }

    public Task SincronizarTodosAsync() =>
        ExecutarSerializadoAsync(CancellationToken.None, SincronizarTodosInternoAsync);

    public Task SincronizarAsync(JobAgendadoModel job) =>
        ExecutarSerializadoAsync(CancellationToken.None, _ => SincronizarInternoAsync(job));

    Task IJobSchedulerOperacoesInternas.SincronizarAsync(JobAgendadoModel job) => SincronizarInternoAsync(job);

    public Task RemoverAsync(int idJobAgendado) =>
        ExecutarSerializadoAsync(CancellationToken.None, _ => RemoverInternoAsync(idJobAgendado));

    Task IJobSchedulerOperacoesInternas.RemoverAsync(int idJobAgendado) => RemoverInternoAsync(idJobAgendado);

    public Task DispararAgoraAsync(int idJobAgendado) =>
        ExecutarSerializadoAsync(CancellationToken.None, token => DispararAgoraInternoAsync(idJobAgendado));

    private async Task SincronizarTodosInternoAsync(CancellationToken cancellationToken)
    {
        await using var context = await _factory.CreateDbContextAsync(cancellationToken);
        var jobs = await context.JobsAgendados.AsNoTracking().ToListAsync(cancellationToken);
        var ids = jobs.Select(job => job.IdJobAgendado).ToHashSet();

        foreach (var job in jobs)
        {
            await SincronizarInternoAsync(job);
        }

        var trigges = await _scheduler.GetTriggerKeys(GroupMatcher<TriggerKey>.GroupEquals(JobConstants.TriggerGroup));
        foreach (var trigger in trigges.Where(item => !ids.Contains(ParseJobId(item.Name))))
        {
            await _scheduler.UnscheduleJob(trigger);
        }
    }

    private async Task SincronizarInternoAsync(JobAgendadoModel job)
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

    private async Task RemoverInternoAsync(int idJobAgendado)
    {
        var triggerKey = CriarTriggerKey(idJobAgendado);
        await _scheduler.UnscheduleJob(triggerKey);
        await _scheduler.DeleteJob(CriarJobKey(idJobAgendado));
    }

    private async Task DispararAgoraInternoAsync(int idJobAgendado)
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

    private async Task ExecutarSerializadoAsync(
        CancellationToken cancellationToken,
        Func<CancellationToken, Task> operacao)
    {
        using var serializacao = await _serializacao.EnterAsync(cancellationToken);
        await operacao(cancellationToken);
    }

    private async Task<T> ExecutarSerializadoAsync<T>(
        CancellationToken cancellationToken,
        Func<CancellationToken, Task<T>> operacao)
    {
        using var serializacao = await _serializacao.EnterAsync(cancellationToken);
        return await operacao(cancellationToken);
    }

    public Task<IReadOnlyDictionary<int, JobAgendamentoInfo>> ObterAgendamentosAsync(IReadOnlyList<int> ids) =>
        ExecutarSerializadoAsync(CancellationToken.None, _ => ObterAgendamentosInternoAsync(ids));

    private async Task<IReadOnlyDictionary<int, JobAgendamentoInfo>> ObterAgendamentosInternoAsync(IReadOnlyList<int> ids)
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

    public Task<JobSchedulerDiagnostico> DiagnosticarAsync(CancellationToken cancellationToken = default) =>
        ExecutarSerializadoAsync(cancellationToken, DiagnosticarInternoAsync);

    private async Task<JobSchedulerDiagnostico> DiagnosticarInternoAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Diagnóstico de agendamentos iniciado. O snapshot é coerente em relação às operações de agendamento; nenhuma alteração será realizada.");

        var dados = await ColetarDadosAsync(cancellationToken);
        var diagnostico = MontarDiagnostico(dados);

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
            diagnostico.ErrosConsultas.Count == 0);

        return diagnostico;
    }

    public Task<JobSchedulerReparo> RepararAsync(CancellationToken cancellationToken = default) =>
        ExecutarSerializadoAsync(cancellationToken, RepararInternoAsync);

    private async Task<JobSchedulerReparo> RepararInternoAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Reconciliação de agendamentos iniciada. O banco é a fonte de verdade; nenhum registro do banco será alterado.");

        var dados = await ColetarDadosAsync(cancellationToken);
        var jobsIniciais = dados.Jobs;
        var erros = new List<string>(dados.Erros);
        var itensLimpeza = new List<ItemLimpezaAgendamento>();

        if (erros.Count == 0)
        {
            var divergenciasIniciais = MontarDiagnostico(dados).Divergencias;
            var limpeza = await LimparOrfaosAsync(dados, divergenciasIniciais, cancellationToken);
            itensLimpeza.AddRange(limpeza.Itens);
            erros.AddRange(limpeza.Erros);

            if (erros.Count == 0)
            {
                dados = await ColetarDadosAsync(cancellationToken);
                erros.AddRange(dados.Erros);
            }
        }

        erros = erros.Distinct(StringComparer.Ordinal).ToList();

        var recursosOrfaosIdentificados = itensLimpeza.Count;
        var recursosRemovidos = itensLimpeza.Count(item => item.Situacao == "Removido");
        var recursosOrfaosPendentes = itensLimpeza.Count(item => item.Situacao == "PendenteExecucao");
        var recursosOrfaosPendentesPreservacao = itensLimpeza.Count(item => item.Situacao == "PendentePreservacao");
        var falhasNaLimpeza = itensLimpeza.Count(item => item.Situacao == "Falha");

        JobSchedulerReparo reparo;

        if (erros.Count > 0)
        {
            var itensComFalha = jobsIniciais
                .Select(job => new ItemReparoAgendamento(
                    job.IdJobAgendado,
                    "Falha",
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    "Consulta incompleta; nenhuma mutação foi realizada."))
                .ToList();

            reparo = new JobSchedulerReparo
            {
                JobsAnalisados = jobsIniciais.Count,
                FalhasPorItem = itensComFalha.Count,
                Itens = itensComFalha,
                RecursosOrfaosIdentificados = recursosOrfaosIdentificados,
                RecursosRemovidos = recursosRemovidos,
                RecursosOrfaosPendentesPorExecucao = recursosOrfaosPendentes,
                RecursosOrfaosPendentesDePreservacao = recursosOrfaosPendentesPreservacao,
                FalhasNaLimpeza = falhasNaLimpeza,
                ItensLimpeza = itensLimpeza,
                ErrosConsultas = erros
            };
        }
        else
        {
            var divergencias = MontarDiagnostico(dados).Divergencias;
            var itens = new List<ItemReparoAgendamento>();
            var pendentes = 0;
            var falhas = 0;

            foreach (var job in dados.Jobs.OrderBy(item => item.IdJobAgendado))
            {
                try
                {
                    var item = await RepararJobAsync(job, dados, divergencias, cancellationToken);
                    itens.Add(item);

                    if (item.Situacao == "PendenteExecucao")
                    {
                        pendentes++;
                    }

                    if (item.Situacao == "Falha")
                    {
                        falhas++;
                    }
                }
                catch (Exception ex)
                {
                    var campos = ExceptionLogging.ObterCampos(ex);
                    _logger.LogError(
                        "Falha no reparo do agendamento. IdJobAgendado={IdJobAgendado}; ExceptionType={ExceptionType}; DatabaseExceptionType={DatabaseExceptionType}; SqlState={SqlState}",
                        job.IdJobAgendado,
                        campos.ExceptionType,
                        campos.DatabaseExceptionType,
                        campos.SqlState);
                    itens.Add(new ItemReparoAgendamento(
                        job.IdJobAgendado,
                        "Falha",
                        Array.Empty<string>(),
                        Array.Empty<string>(),
                        string.Empty));
                    falhas++;
                }
            }

            reparo = new JobSchedulerReparo
            {
                JobsAnalisados = dados.Jobs.Count,
                JobsCriadosOuCorrigidos = itens.Count(item =>
                    item.Operacoes.Any(operacao => operacao.StartsWith("Job", StringComparison.Ordinal))),
                TriggersCriadasOuCorrigidas = itens.Count(item =>
                    item.Operacoes.Any(operacao => operacao.StartsWith("Trigger", StringComparison.Ordinal))),
                RecursosConsistentes = itens.Count(item => item.Situacao == "Consistente"),
                ItensPendentesPorExecucao = pendentes,
                FalhasPorItem = falhas,
                Itens = itens,
                RecursosOrfaosIdentificados = recursosOrfaosIdentificados,
                RecursosRemovidos = recursosRemovidos,
                RecursosOrfaosPendentesPorExecucao = recursosOrfaosPendentes,
                RecursosOrfaosPendentesDePreservacao = recursosOrfaosPendentesPreservacao,
                FalhasNaLimpeza = falhasNaLimpeza,
                ItensLimpeza = itensLimpeza,
                ErrosConsultas = erros
            };
        }

        _logger.LogInformation(
            "Reconciliação de agendamentos concluída. JobsAnalisados={JobsAnalisados}; JobsCriadosOuCorrigidos={JobsCriadosOuCorrigidos}; TriggersCriadasOuCorrigidas={TriggersCriadasOuCorrigidas}; RecursosConsistentes={RecursosConsistentes}; ItensPendentesPorExecucao={ItensPendentesPorExecucao}; FalhasPorItem={FalhasPorItem}; RecursosOrfaosIdentificados={RecursosOrfaosIdentificados}; RecursosRemovidos={RecursosRemovidos}; RecursosOrfaosPendentesPorExecucao={RecursosOrfaosPendentesPorExecucao}; RecursosOrfaosPendentesDePreservacao={RecursosOrfaosPendentesDePreservacao}; FalhasNaLimpeza={FalhasNaLimpeza}; ErrosConsultas={ErrosConsultas}; Sucesso={Sucesso}",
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
            string.Join(";", reparo.ErrosConsultas),
            reparo.Sucesso);

        return reparo;
    }

    private async Task<(IReadOnlyList<ItemLimpezaAgendamento> Itens, IReadOnlyList<string> Erros)> LimparOrfaosAsync(
        DadosAgendamento dados,
        IReadOnlyList<DivergenciaAgendamento> divergencias,
        CancellationToken cancellationToken)
    {
        var categoriasAlvo = new[] { "JobOrfao", "TriggerRecorrenteOrfao", "TriggerManualOrfao" };
        var alvos = divergencias
            .Where(item => categoriasAlvo.Contains(item.Categoria, StringComparer.Ordinal))
            .ToList();

        if (alvos.Count == 0)
        {
            return (Array.Empty<ItemLimpezaAgendamento>(), Array.Empty<string>());
        }

        var erros = new List<string>();
        var fireInstances = await ExecutarConsultaAsync(
            "Quartz.FireInstances.Limpeza",
            () => ConsultarFireInstancesAtivasAsync(cancellationToken),
            erros);
        var itens = new List<ItemLimpezaAgendamento>();

        if (erros.Count > 0)
        {
            foreach (var alvo in alvos)
            {
                itens.Add(new ItemLimpezaAgendamento(
                    TipoLimpeza(alvo.Categoria),
                    ChaveLimpeza(alvo),
                    alvo.IdJobAgendado,
                    "PendenteExecucao",
                    Array.Empty<string>(),
                    "Consulta de execuções ativas falhou; nenhuma remoção foi realizada.",
                    false));
            }

            return (itens, erros);
        }

        var chavesJobs = alvos
            .Where(item => item.Categoria == "JobOrfao")
            .Select(item => item.JobKey)
            .ToHashSet(StringComparer.Ordinal);
        var chavesTriggersRecorrentes = alvos
            .Where(item => item.Categoria == "TriggerRecorrenteOrfao")
            .Select(item => item.TriggerKey)
            .ToHashSet(StringComparer.Ordinal);
        var chavesTriggersManuais = alvos
            .Where(item => item.Categoria == "TriggerManualOrfao")
            .Select(item => item.TriggerKey)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var trigger in dados.TriggersRecorrentes
                     .Where(item => item?.Key != null && chavesTriggersRecorrentes.Contains(item.Key.ToString()))
                     .ToList())
        {
            var chave = trigger.Key.ToString();
            itens.Add(await RemoverRecursoAsync(
                "TriggerRecorrenteOrfao",
                chave,
                ObterIdTrigger(trigger),
                null,
                trigger.Key,
                fireInstances,
                async () =>
                {
                    await _scheduler.UnscheduleJob(trigger.Key);
                    return "TriggerRemovida";
                }));
        }

        foreach (var trigger in dados.TriggersManuais
                     .Where(item => item?.Key != null && chavesTriggersManuais.Contains(item.Key.ToString()))
                     .ToList())
        {
            var chave = trigger.Key.ToString();
            itens.Add(await RemoverRecursoAsync(
                "TriggerManualOrfao",
                chave,
                ObterIdTrigger(trigger),
                null,
                trigger.Key,
                fireInstances,
                async () =>
                {
                    await _scheduler.UnscheduleJob(trigger.Key);
                    return "TriggerRemovida";
                }));
        }

        foreach (var detail in dados.JobDetails
                     .Where(item => item?.Key != null && chavesJobs.Contains(item.Key.ToString()))
                     .ToList())
        {
            var chave = detail.Key.ToString();
            var bloqueio = await VerificarTriggersAssociadasAsync(detail, chave, fireInstances, cancellationToken);
            if (bloqueio != null)
            {
                itens.Add(bloqueio);
                continue;
            }

            itens.Add(await RemoverRecursoAsync(
                "JobDetailOrfao",
                chave,
                ObterIdPorNome(detail.Key.Name),
                detail.Key,
                null,
                fireInstances,
                async () =>
                {
                    await _scheduler.DeleteJob(detail.Key);
                    return "JobRemovido";
                }));
        }

        return (itens, Array.Empty<string>());
    }

    private async Task<ItemLimpezaAgendamento> RemoverRecursoAsync(
        string tipo,
        string chave,
        int? idJobAgendado,
        JobKey jobKey,
        TriggerKey triggerKey,
        IReadOnlyList<FireInstance> fireInstances,
        Func<Task<string>> remover)
    {
        if (TemExecucaoAtiva(fireInstances, jobKey, triggerKey))
        {
            return new ItemLimpezaAgendamento(
                tipo,
                chave,
                idJobAgendado,
                "PendenteExecucao",
                Array.Empty<string>(),
                "Execução ativa detectada; nenhuma remoção foi realizada.",
                true);
        }

        try
        {
            var operacao = await remover();
            return new ItemLimpezaAgendamento(
                tipo,
                chave,
                idJobAgendado,
                "Removido",
                new[] { operacao },
                string.Empty,
                false);
        }
        catch (Exception ex)
        {
            var campos = ExceptionLogging.ObterCampos(ex);
            _logger.LogError(
                "Falha na limpeza de recurso órfão. Tipo={Tipo}; Chave={Chave}; ExceptionType={ExceptionType}; DatabaseExceptionType={DatabaseExceptionType}; SqlState={SqlState}",
                tipo,
                chave,
                campos.ExceptionType,
                campos.DatabaseExceptionType,
                campos.SqlState);
            return new ItemLimpezaAgendamento(
                tipo,
                chave,
                idJobAgendado,
                "Falha",
                Array.Empty<string>(),
                string.Empty,
                false);
        }
    }

    private async Task<ItemLimpezaAgendamento> VerificarTriggersAssociadasAsync(
        IJobDetail detail,
        string chave,
        IReadOnlyList<FireInstance> fireInstances,
        CancellationToken cancellationToken)
    {
        if (TemExecucaoAtiva(fireInstances, detail.Key, null))
        {
            return new ItemLimpezaAgendamento(
                "JobDetailOrfao",
                chave,
                ObterIdPorNome(detail.Key.Name),
                "PendenteExecucao",
                Array.Empty<string>(),
                "Execução ativa detectada; nenhuma remoção foi realizada.",
                true);
        }

        IReadOnlyList<ITrigger> associadas;
        try
        {
            associadas = await _scheduler.GetTriggersOfJob(detail.Key, cancellationToken);
        }
        catch (Exception ex)
        {
            var campos = ExceptionLogging.ObterCampos(ex);
            _logger.LogError(
                "Falha na consulta de triggers associadas. JobKey={Chave}; ExceptionType={ExceptionType}; DatabaseExceptionType={DatabaseExceptionType}; SqlState={SqlState}",
                chave,
                campos.ExceptionType,
                campos.DatabaseExceptionType,
                campos.SqlState);
            return new ItemLimpezaAgendamento(
                "JobDetailOrfao",
                chave,
                ObterIdPorNome(detail.Key.Name),
                "Falha",
                Array.Empty<string>(),
                string.Empty,
                false);
        }

        if (associadas.Count == 0)
        {
            return null;
        }

        var chaves = associadas
            .Where(item => item?.Key != null)
            .Select(item => item.Key.ToString())
            .OrderBy(item => item, StringComparer.Ordinal)
            .ToArray();
        return new ItemLimpezaAgendamento(
            "JobDetailOrfao",
            chave,
            ObterIdPorNome(detail.Key.Name),
            "PendentePreservacao",
            Array.Empty<string>(),
            $"Exclusão em cascata evitada; triggers associadas preservadas: {string.Join(";", chaves)}",
            false);
    }

    private static string TipoLimpeza(string categoria) => categoria switch
    {
        "JobOrfao" => "JobDetailOrfao",
        "TriggerRecorrenteOrfao" => "TriggerRecorrenteOrfao",
        "TriggerManualOrfao" => "TriggerManualOrfao",
        _ => categoria
    };

    private static string ChaveLimpeza(DivergenciaAgendamento alvo) =>
        alvo.Categoria == "JobOrfao" ? alvo.JobKey : alvo.TriggerKey;

    private async Task<DadosAgendamento> ColetarDadosAsync(CancellationToken cancellationToken)
    {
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

        return new DadosAgendamento(
            jobs,
            jobHeaders,
            jobDetails,
            triggersRecorrentesHeaders,
            triggersRecorrentes,
            triggersManuaisHeaders,
            triggersManuais,
            fireInstances,
            erros);
    }

    private static JobSchedulerDiagnostico MontarDiagnostico(DadosAgendamento dados)
    {
        var podeClassificar = dados.Erros.Count == 0;
        var divergencias = podeClassificar
            ? ClassificarDivergencias(
                dados.Jobs,
                dados.JobDetails,
                dados.TriggersRecorrentesHeaders,
                dados.TriggersRecorrentes,
                dados.TriggersManuais,
                dados.FireInstances)
            : new List<DivergenciaAgendamento>();

        var manuais = podeClassificar
            ? ClassificarTriggersManuais(dados.Jobs, dados.TriggersManuais, dados.FireInstances)
            : new List<TriggerManualDiagnostico>();

        return new JobSchedulerDiagnostico
        {
            JobsBanco = dados.Jobs.Count,
            JobDetailsPaperFlow = dados.JobHeaders.Count,
            TriggersRecorrentes = dados.TriggersRecorrentesHeaders.Count,
            TriggersManuais = dados.TriggersManuaisHeaders.Count,
            FireInstancesAtivas = dados.FireInstances.Count,
            Divergencias = divergencias,
            TriggersManuaisDetalhes = manuais,
            ErrosConsultas = dados.Erros
        };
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

    private async Task<ItemReparoAgendamento> RepararJobAsync(
        JobAgendadoModel job,
        DadosAgendamento dados,
        IReadOnlyList<DivergenciaAgendamento> divergencias,
        CancellationToken cancellationToken)
    {
        var jobKey = CriarJobKey(job.IdJobAgendado);
        var triggerKey = CriarTriggerKey(job.IdJobAgendado);
        var divergentes = divergencias
            .Where(item => item.IdJobAgendado == job.IdJobAgendado &&
                item.Categoria is "JobAusenteQuartz" or "TriggerRecorrenteAusente"
                    or "ConfiguracaoDivergente" or "EstadoDivergente")
            .Select(item => item.Categoria)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(item => item, StringComparer.Ordinal)
            .ToArray();

        var jobAtual = dados.JobDetails
            .FirstOrDefault(item => item?.Key != null && item.Key.Equals(jobKey));
        var triggerAtual = dados.TriggersRecorrentes
            .FirstOrDefault(item => item?.Key != null && item.Key.Equals(triggerKey));
        var possuiAlgumTrigger = triggerAtual != null ||
            dados.TriggersManuais.Any(item => item?.JobKey != null && item.JobKey.Equals(jobKey));

        var jobDivergente = jobAtual != null &&
            ConfiguracaoJobDivergente(jobAtual, CriarJobDetail(job.IdJobAgendado));
        var triggerDivergente = triggerAtual != null &&
            TriggerDivergente(triggerAtual, job, jobKey, triggerKey);
        var precisaJob = jobAtual == null || jobDivergente;
        var precisaTrigger = (triggerAtual == null && job.Ativo) || triggerDivergente;
        var precisaEstado = divergentes.Contains("EstadoDivergente");

        if (!precisaJob && !precisaTrigger && !precisaEstado)
        {
            return new ItemReparoAgendamento(
                job.IdJobAgendado,
                "Consistente",
                divergentes,
                Array.Empty<string>(),
                string.Empty);
        }

        if (!job.Ativo && jobAtual == null && !possuiAlgumTrigger && !triggerDivergente && !precisaEstado)
        {
            return new ItemReparoAgendamento(
                job.IdJobAgendado,
                "Consistente",
                divergentes,
                Array.Empty<string>(),
                "Job inativo sem trigger: ausência aceita.");
        }

        if (TemExecucaoAtiva(dados.FireInstances, jobKey, triggerKey))
        {
            return Pendente(job.IdJobAgendado, divergentes);
        }

        var fireInstancesAtuais = await ConsultarFireInstancesAtivasAsync(cancellationToken);
        if (TemExecucaoAtiva(fireInstancesAtuais, jobKey, triggerKey))
        {
            return Pendente(job.IdJobAgendado, divergentes);
        }

        var operacoes = new List<string>();

        if (precisaJob && (job.Ativo || possuiAlgumTrigger))
        {
            await _scheduler.AddJob(
                CriarJobDetail(job.IdJobAgendado),
                new AddJobOptions
                {
                    Replace = jobAtual != null,
                    StoreNonDurableWhileAwaitingScheduling = true
                },
                cancellationToken);
            operacoes.Add(jobAtual == null ? "JobDetailCriado" : "JobDetailCorrigido");
        }

        if (precisaTrigger)
        {
            var novoTrigger = CriarTrigger(job, jobKey, triggerKey);
            if (triggerAtual == null)
            {
                await _scheduler.ScheduleJob(
                    novoTrigger,
                    new ScheduleJobOptions { Paused = !job.Ativo },
                    cancellationToken);
                operacoes.Add("TriggerCriada");
            }
            else
            {
                await _scheduler.RescheduleJob(triggerKey, novoTrigger, cancellationToken);
                operacoes.Add("TriggerCorrigida");
            }
        }

        if (precisaEstado || operacoes.Any(item => item is "TriggerCriada" or "TriggerCorrigida"))
        {
            var estado = await _scheduler.GetTriggerState(triggerKey, cancellationToken);
            if (job.Ativo && estado == TriggerState.Paused)
            {
                await _scheduler.ResumeTrigger(triggerKey, cancellationToken);
                operacoes.Add("TriggerReativada");
            }
            else if (!job.Ativo && estado != TriggerState.Paused)
            {
                await _scheduler.PauseTrigger(triggerKey, cancellationToken);
                operacoes.Add("TriggerPausada");
            }
        }

        return new ItemReparoAgendamento(job.IdJobAgendado, "Corrigido", divergentes, operacoes, string.Empty);
    }

    private static bool TriggerDivergente(
        ITrigger atual,
        JobAgendadoModel job,
        JobKey jobKey,
        TriggerKey triggerKey)
    {
        try
        {
            return ConfiguracaoTriggerDivergente(atual, CriarTrigger(job, jobKey, triggerKey));
        }
        catch (Exception)
        {
            return true;
        }
    }

    private static ItemReparoAgendamento Pendente(
        int idJobAgendado,
        IReadOnlyList<string> divergentes) =>
        new(
            idJobAgendado,
            "PendenteExecucao",
            divergentes,
            Array.Empty<string>(),
            "Execução ativa detectada; nenhuma mutação foi realizada.");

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
