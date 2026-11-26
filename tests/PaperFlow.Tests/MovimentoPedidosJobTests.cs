using Microsoft.Extensions.Logging;
using PaperFlow.Services;
using PaperFlow.Services.Enums;
using Quartz;

namespace PaperFlow.Tests;

public class MovimentoPedidosJobTests
{
    private const string MensagemSegura = "Falha segura do workflow.";
    private const string SegredoOriginal = "segredo original";

    private static (
        MovimentoPedidosJob Job,
        ContextoFalso Contexto,
        WorkflowFalso Workflow,
        TestLogger<MovimentoPedidosJob> Logger) CriarJob(WorkflowFalso? workflow = null)
    {
        workflow ??= new WorkflowFalso();
        var logger = new TestLogger<MovimentoPedidosJob>();
        var job = new MovimentoPedidosJob(workflow, logger);
        return (job, new ContextoFalso(), workflow, logger);
    }

    [Fact]
    public void Construtor_DeveDependerApenasDoWorkflowEDoLogger()
    {
        var parametros = typeof(MovimentoPedidosJob).GetConstructors().Single().GetParameters();

        Assert.Equal(2, parametros.Length);
        Assert.Equal(typeof(IMovimentoPedidosWorkflowService), parametros[0].ParameterType);
        Assert.Equal(typeof(ILogger<MovimentoPedidosJob>), parametros[1].ParameterType);
        Assert.DoesNotContain(parametros, parametro => parametro.ParameterType == typeof(IJobAgendadoConsulta));
        Assert.DoesNotContain(parametros, parametro => parametro.ParameterType == typeof(IJobExecucaoService));
        Assert.DoesNotContain(parametros, parametro => parametro.ParameterType == typeof(IRelatorioMovimentoService));
        Assert.DoesNotContain(parametros, parametro => parametro.ParameterType == typeof(IRelatorioMovimentoHtmlRenderer));
        Assert.DoesNotContain(parametros, parametro => parametro.ParameterType == typeof(IEmailService));
        Assert.DoesNotContain(parametros, parametro => parametro.ParameterType == typeof(IJobAgendadoService));
    }

    [Fact]
    public async Task Execute_DeveDelegarDadosDoContextoAoWorkflow()
    {
        var (job, contexto, workflow, _) = CriarJob();
        using var cancellation = new CancellationTokenSource();
        var antes = PaperFlowTime.Now;

        await job.Execute(contexto, cancellation.Token);

        var depois = PaperFlowTime.Now;
        var chamada = workflow.Chamada;
        Assert.NotNull(chamada);
        Assert.Equal(123, chamada.IdJobAgendado);
        Assert.Equal(JobAgendadoOrigem.Manual, chamada.Origem);
        Assert.Equal("fire-teste", chamada.JobTrigger);
        Assert.Equal(cancellation.Token, chamada.Token);
        Assert.True(chamada.Token.CanBeCanceled);
        Assert.False(chamada.Token.IsCancellationRequested);
        Assert.Equal(0, chamada.DataReferencia.Second);
        Assert.Equal(0, chamada.DataReferencia.Millisecond);
        Assert.InRange(
            chamada.DataReferencia,
            new DateTime(antes.Year, antes.Month, antes.Day, antes.Hour, antes.Minute, 0),
            new DateTime(depois.Year, depois.Month, depois.Day, depois.Hour, depois.Minute, 0));
    }

    [Fact]
    public async Task Execute_ComWorkflowIdempotente_NaoDeveSinalizarFalhaAoQuartz()
    {
        var (job, contexto, workflow, logger) = CriarJob();
        workflow.Resultado = MovimentoPedidosWorkflowResultado.ComIdempotencia();

        await job.Execute(contexto, CancellationToken.None);

        Assert.Contains(logger.Entries, item =>
            item.Message.Contains("idempotente", StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Entries, item => item.Level == LogLevel.Error);
    }

    [Fact]
    public async Task Execute_ComWorkflowEmFalha_DeveTraduzirParaJobExecutionException()
    {
        var original = new InvalidOperationException(SegredoOriginal);
        var secundaria = new InvalidOperationException("segredo secundário");
        var (job, contexto, workflow, logger) = CriarJob();
        workflow.Resultado = MovimentoPedidosWorkflowResultado.ComFalha(
            new JobExecucaoResultado(JobExecucaoResultadoCategoria.Email, MensagemSegura),
            original,
            JobExecucaoResultadoCategoria.Persistencia,
            secundaria);

        var lancada = await Assert.ThrowsAsync<JobExecutionException>(
            () => job.Execute(contexto, CancellationToken.None).AsTask());

        Assert.Equal(MensagemSegura, lancada.Message);
        Assert.Same(original, lancada.InnerException);
        Assert.False(lancada.RefireImmediately);
        Assert.False(lancada.UnscheduleFiringTrigger);
        Assert.False(lancada.UnscheduleAllTriggers);
        Assert.DoesNotContain(SegredoOriginal, lancada.Message);
        var entrada = Assert.Single(logger.Entries, item => item.Level == LogLevel.Error);
        Assert.Null(entrada.Exception);
        Assert.Equal("System.InvalidOperationException", entrada.Values["ExceptionType"]);
        Assert.Equal(
            JobExecucaoResultadoCategoria.Persistencia,
            Assert.IsType<JobExecucaoResultadoCategoria>(entrada.Values["Categoria"]));
        Assert.DoesNotContain("segredo secundário", entrada.Message);
        Assert.DoesNotContain("segredo secundário", entrada.Values.Values.OfType<string>());
    }

    [Fact]
    public async Task Execute_ComWorkflowCancelado_DeveRelancarExcecaoELogarCancelamento()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var cancelada = new OperationCanceledException("cancelamento solicitado", cancellation.Token);
        var (job, contexto, workflow, logger) = CriarJob();
        workflow.Resultado = MovimentoPedidosWorkflowResultado.ComCancelamento(
            cancelada,
            JobExecucaoResultadoCategoria.Cancelamento);

        var lancada = await Assert.ThrowsAsync<OperationCanceledException>(
            () => job.Execute(contexto, cancellation.Token).AsTask());

        Assert.Same(cancelada, lancada);
        Assert.Contains(logger.Entries, item =>
            item.Message.Contains("cancelada e registrada sem sinalização de falha operacional", StringComparison.Ordinal));
        var entrada = Assert.Single(logger.Entries, item => item.Level == LogLevel.Error);
        Assert.Null(entrada.Exception);
        Assert.Equal(
            JobExecucaoResultadoCategoria.Cancelamento,
            Assert.IsType<JobExecucaoResultadoCategoria>(entrada.Values["Categoria"]));
        Assert.DoesNotContain("cancelamento solicitado", entrada.Message);
    }

    [Fact]
    public async Task Execute_QuandoWorkflowLancaExcecaoInesperada_DeveSinalizarFalhaInfraestrutura()
    {
        var falha = new InvalidOperationException("segredo técnico");
        var (job, contexto, workflow, _) = CriarJob();
        workflow.Falha = falha;

        var lancada = await Assert.ThrowsAsync<JobExecutionException>(
            () => job.Execute(contexto, CancellationToken.None).AsTask());

        Assert.Equal("Falha operacional não classificada na execução do job.", lancada.Message);
        Assert.Same(falha, lancada.InnerException);
        Assert.False(lancada.RefireImmediately);
        Assert.False(lancada.UnscheduleFiringTrigger);
        Assert.False(lancada.UnscheduleAllTriggers);
        Assert.DoesNotContain("segredo técnico", lancada.Message);
    }

    private sealed class ContextoFalso : IJobExecutionContext
    {
        public JobDataMap MergedJobDataMap { get; } = new()
        {
            [JobConstants.IdJobAgendadoKey] = 123,
            [JobConstants.OrigemKey] = JobAgendadoOrigem.Manual.ToString()
        };

        public IScheduler Scheduler => null!;
        public ITrigger Trigger => null!;
        public ICalendar Calendar => null!;
        public bool Recovering => false;
        public TriggerKey RecoveringTriggerKey => null!;
        public int RefireCount => 0;
        public int RetryAttempt => 0;
        public RetryPolicy RetryPolicy => null!;
        public ExecutionOutcome Outcome => default!;
        public bool RetryScheduled => false;
        public IJobDetail JobDetail => null!;
        public IJob JobInstance => null!;
        public DateTimeOffset FireTimeUtc => DateTimeOffset.UtcNow;
        public DateTimeOffset? ScheduledFireTimeUtc => null;
        public DateTimeOffset? PreviousFireTimeUtc => null;
        public DateTimeOffset? NextFireTimeUtc => null;
        public string FireInstanceId => "fire-teste";
        public object? Result { get; set; }
        public TimeSpan JobRunTime => TimeSpan.Zero;
        public CancellationToken CancellationToken => CancellationToken.None;

        public void ReportProgress(int progress, string? message)
        {
        }
    }

    private sealed record ChamadaWorkflow(
        int IdJobAgendado,
        DateTime DataReferencia,
        JobAgendadoOrigem Origem,
        string JobTrigger,
        CancellationToken Token);

    private sealed class WorkflowFalso : IMovimentoPedidosWorkflowService
    {
        public MovimentoPedidosWorkflowResultado Resultado { get; set; } = MovimentoPedidosWorkflowResultado.Sucesso();

        public Exception? Falha { get; set; }

        public ChamadaWorkflow? Chamada { get; private set; }

        public Task<MovimentoPedidosWorkflowResultado> ExecutarAsync(
            int idJobAgendado,
            DateTime dataReferencia,
            JobAgendadoOrigem origem,
            string jobTrigger,
            CancellationToken cancellationToken = default)
        {
            Chamada = new ChamadaWorkflow(idJobAgendado, dataReferencia, origem, jobTrigger, cancellationToken);
            return Falha is not null
                ? Task.FromException<MovimentoPedidosWorkflowResultado>(Falha)
                : Task.FromResult(Resultado);
        }
    }
}
