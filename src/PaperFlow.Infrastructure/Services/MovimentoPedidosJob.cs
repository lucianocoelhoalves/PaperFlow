using Microsoft.Extensions.Logging;
using PaperFlow.Observability;
using PaperFlow.Services.Enums;
using Quartz;

namespace PaperFlow.Services;

[DisallowConcurrentExecution]
public sealed class MovimentoPedidosJob : IJob
{
    private static readonly JobExecucaoResultado ResultadoInfraestrutura = new(
        JobExecucaoResultadoCategoria.Infraestrutura,
        "Falha operacional não classificada na execução do job.");

    private readonly IMovimentoPedidosWorkflowService _workflow;
    private readonly ILogger<MovimentoPedidosJob> _logger;

    public MovimentoPedidosJob(
        IMovimentoPedidosWorkflowService workflow,
        ILogger<MovimentoPedidosJob> logger)
    {
        _workflow = workflow;
        _logger = logger;
    }

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        var idJobAgendado = context.MergedJobDataMap.GetInt(JobConstants.IdJobAgendadoKey);
        var origem = ObterOrigem(context);
        var referencia = ObterReferencia(origem, context, PaperFlowTime.Now);
        var trigger = context.Trigger?.Key?.ToString() ?? context.FireInstanceId;

        MovimentoPedidosWorkflowResultado resultado;
        try
        {
            resultado = await _workflow.ExecutarAsync(
                idJobAgendado,
                referencia,
                origem,
                trigger,
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw CriarExcecaoQuartz(ResultadoInfraestrutura, ex);
        }

        if (resultado.Idempotente)
        {
            _logger.LogInformation(
                "Execução reconhecida como idempotente. JobAgendado={IdJobAgendado} Referencia={DataReferencia}",
                idJobAgendado,
                referencia);
            return;
        }

        if (resultado.Falha is { } falha)
        {
            RegistrarFalhaSecundariaSeNecessario(resultado);
            throw CriarExcecaoQuartz(falha, resultado.ExcecaoOriginal);
        }

        if (resultado.Cancelado)
        {
            RegistrarFalhaSecundariaSeNecessario(resultado);
            _logger.LogInformation(
                "Execução cancelada e registrada sem sinalização de falha operacional. JobAgendado={IdJobAgendado}",
                idJobAgendado);

            if (resultado.ExcecaoOriginal is OperationCanceledException cancelada)
            {
                throw cancelada;
            }

            throw new OperationCanceledException(cancellationToken);
        }
    }

    private static JobAgendadoOrigem ObterOrigem(IJobExecutionContext context)
    {
        var valor = context.MergedJobDataMap.GetString(JobConstants.OrigemKey);
        return Enum.TryParse<JobAgendadoOrigem>(valor, out var origem) ? origem : JobAgendadoOrigem.Agendado;
    }

    private static DateTime ObterReferencia(JobAgendadoOrigem origem, IJobExecutionContext context, DateTime agora)
    {
        var comMinuto = new DateTime(agora.Year, agora.Month, agora.Day, agora.Hour, agora.Minute, 0);
        if (origem != JobAgendadoOrigem.Agendado)
        {
            return comMinuto;
        }

        if (context.Trigger is ICronTrigger cron)
        {
            var instante = new DateTimeOffset(agora, PaperFlowTime.FusoHorario.GetUtcOffset(agora));
            return TimeZoneInfo.ConvertTime(instante, cron.TimeZone).DateTime.Date;
        }

        if (context.Trigger is IDailyTimeIntervalTrigger or ICalendarIntervalTrigger)
        {
            return agora.Date;
        }

        return comMinuto;
    }

    private void RegistrarFalhaSecundariaSeNecessario(MovimentoPedidosWorkflowResultado resultado)
    {
        if (resultado.CategoriaFalhaSecundaria is not { } categoria)
        {
            return;
        }

        if (resultado.ExcecaoFalhaSecundaria is { } excecao)
        {
            RegistrarFalhaSecundaria(excecao, categoria);
            return;
        }

        RegistrarFalhaSecundaria(categoria);
    }

    private void RegistrarFalhaSecundaria(JobExecucaoResultadoCategoria categoria) =>
        _logger.LogError(
            "Falha secundária ao registrar a execução. Categoria={Categoria}",
            categoria);

    private void RegistrarFalhaSecundaria(Exception exception, JobExecucaoResultadoCategoria categoria)
    {
        var campos = ExceptionLogging.ObterCampos(exception);
        _logger.LogError(
            "Falha secundária ao registrar a execução. Categoria={Categoria} TipoExcecao={ExceptionType} TipoBanco={DatabaseExceptionType} SqlState={SqlState}",
            categoria,
            campos.ExceptionType,
            campos.DatabaseExceptionType,
            campos.SqlState);
    }

    private static JobExecutionException CriarExcecaoQuartz(
        JobExecucaoResultado resultado,
        Exception excecaoOriginal)
    {
        return excecaoOriginal == null
            ? new JobExecutionException(resultado.MensagemSegura)
            {
                RefireImmediately = false,
                UnscheduleFiringTrigger = false,
                UnscheduleAllTriggers = false
            }
            : new JobExecutionException(resultado.MensagemSegura, excecaoOriginal)
            {
                RefireImmediately = false,
                UnscheduleFiringTrigger = false,
                UnscheduleAllTriggers = false
            };
    }
}
