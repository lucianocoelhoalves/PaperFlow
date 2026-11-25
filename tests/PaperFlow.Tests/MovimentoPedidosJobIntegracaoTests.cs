using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;
using Quartz;

namespace PaperFlow.Tests;

public class MovimentoPedidosJobIntegracaoTests : IAsyncLifetime
{
    private SqliteTestDatabase _database = null!;
    private JobExecucaoService _execucoes = null!;
    private int _idJob;

    public async Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _execucoes = new JobExecucaoService(_database.Factory);
        await _database.SeedAsync(new JobAgendadoModel
        {
            Nome = "Job de integração",
            Email = "destino@example.com",
            Tipo = JobAgendadoTipo.MovimentoPedidos,
            Frequencia = JobAgendadoFrequencia.Intervalo,
            IntervaloMinutos = 15,
            EnviarSemMovimentacao = true
        });
        await using var context = _database.CreateContext();
        _idJob = await context.JobsAgendados.Select(job => job.IdJobAgendado).SingleAsync();
    }

    public Task DisposeAsync() => _database.DisposeAsync().AsTask();

    private static RelatorioMovimentoData CriarRelatorio(int pedidos) => new()
    {
        DataReferencia = new DateTime(2026, 11, 24),
        ResumoGeral = new RelatorioMovimentoResumo
        {
            Pedidos = pedidos,
            Pacotes = pedidos * 2,
            ValorTotal = pedidos * 10.5
        }
    };

    private async Task<List<JobExecucaoModel>> ListarAsync()
    {
        await using var context = _database.CreateContext();
        return await context.JobExecucoes.AsNoTracking().Include(item => item.Emails).ToListAsync();
    }

    private (MovimentoPedidosJob Job, ContextoJobFalso Contexto, EmailFalsoIntegracao Email) CriarJob(
        RelatorioFalsoIntegracao? relatorio = null,
        EmailFalsoIntegracao? email = null)
    {
        email ??= new EmailFalsoIntegracao();
        relatorio ??= new RelatorioFalsoIntegracao();
        var jobs = new JobsFalsoIntegracao(new JobAgendadoModel
        {
            IdJobAgendado = _idJob,
            Nome = "Job de integração",
            Email = "destino@example.com",
            Tipo = JobAgendadoTipo.MovimentoPedidos,
            Frequencia = JobAgendadoFrequencia.Intervalo,
            IntervaloMinutos = 15,
            EnviarSemMovimentacao = true
        });
        var job = new MovimentoPedidosJob(
            jobs,
            _execucoes,
            relatorio,
            new RendererFalsoIntegracao(),
            email,
            new TestLogger<MovimentoPedidosJob>());
        return (job, new ContextoJobFalso(_idJob), email);
    }

    [Fact]
    public async Task Execute_ComServicoDeExecucaoReal_Sucesso_DevePersistirConclusaoEEmail()
    {
        var (job, contexto, email) = CriarJob();

        await job.Execute(contexto, CancellationToken.None);

        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Concluido, execucao.Status);
        Assert.True(execucao.EnviouEmail);
        Assert.Equal(2, execucao.QuantidadePedidos);
        Assert.Equal(4, execucao.Pacotes);
        Assert.Equal(21, execucao.ValorTotal);
        Assert.Equal("Relatório enviado com 2 pedido(s).", execucao.Resultado);
        Assert.Null(execucao.ErroDetalhes);
        Assert.NotNull(execucao.FinalizadoEm);
        var registro = Assert.Single(execucao.Emails);
        Assert.Equal(JobEmailStatus.Enviado, registro.Status);
        Assert.Equal("destino@example.com", registro.Destinatario);
        Assert.Single(email.Envios);
    }

    [Fact]
    public async Task Execute_ComServicoDeExecucaoReal_Duplicidade_DeveManterExecucoesExistentes()
    {
        var agora = PaperFlowTime.Now;
        var referencias = new[]
        {
            new DateTime(agora.Year, agora.Month, agora.Day, agora.Hour, agora.Minute, 0).AddMinutes(-1),
            new DateTime(agora.Year, agora.Month, agora.Day, agora.Hour, agora.Minute, 0),
            new DateTime(agora.Year, agora.Month, agora.Day, agora.Hour, agora.Minute, 0).AddMinutes(1)
        };
        foreach (var referencia in referencias)
        {
            await _database.SeedAsync(new JobExecucaoModel
            {
                IdJobAgendado = _idJob,
                DataReferencia = referencia,
                IniciadoEm = agora.AddMinutes(-2),
                Status = JobExecucaoStatus.Executando,
                Resultado = "Execução iniciada."
            });
        }

        var (job, contexto, email) = CriarJob();

        await job.Execute(contexto, CancellationToken.None);

        var execucoes = await ListarAsync();
        Assert.Equal(3, execucoes.Count);
        Assert.All(execucoes, item => Assert.Equal(JobExecucaoStatus.Executando, item.Status));
        Assert.All(execucoes, item => Assert.Empty(item.Emails));
        Assert.Empty(email.Envios);
    }

    [Fact]
    public async Task Execute_ComServicoDeExecucaoReal_FalhaDeRelatorio_DevePersistirFalhaSegura()
    {
        var falha = new InvalidOperationException("segredo técnico");
        var (job, contexto, email) = CriarJob(
            relatorio: new RelatorioFalsoIntegracao { Falha = falha });

        var lancada = await Assert.ThrowsAsync<JobExecutionException>(
            () => job.Execute(contexto, CancellationToken.None).AsTask());

        Assert.Equal("Não foi possível gerar o relatório de movimentação.", lancada.Message);
        Assert.Same(falha, lancada.InnerException);
        Assert.False(lancada.RefireImmediately);
        Assert.False(lancada.UnscheduleFiringTrigger);
        Assert.False(lancada.UnscheduleAllTriggers);
        Assert.DoesNotContain("segredo técnico", lancada.Message);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Falhou, execucao.Status);
        Assert.Equal("Não foi possível gerar o relatório de movimentação.", execucao.Resultado);
        Assert.Null(execucao.ErroDetalhes);
        Assert.Empty(execucao.Emails);
        Assert.Empty(email.Envios);
    }

    [Fact]
    public async Task Execute_ComServicoDeExecucaoReal_Cancelamento_DevePersistirCanceladoSemFalha()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var falha = new OperationCanceledException("cancelamento solicitado", cancellation.Token);
        var (job, contexto, _) = CriarJob(
            email: new EmailFalsoIntegracao { Falha = falha });

        var lancada = await Assert.ThrowsAsync<OperationCanceledException>(
            () => job.Execute(contexto, cancellation.Token).AsTask());

        Assert.Same(falha, lancada);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Cancelado, execucao.Status);
        Assert.Equal("Execução cancelada.", execucao.Resultado);
        Assert.Null(execucao.ErroDetalhes);
        Assert.Empty(execucao.Emails);
    }

    private sealed class ContextoJobFalso : IJobExecutionContext
    {
        public ContextoJobFalso(int idJobAgendado)
        {
            MergedJobDataMap = new JobDataMap
            {
                [JobConstants.IdJobAgendadoKey] = idJobAgendado,
                [JobConstants.OrigemKey] = JobAgendadoOrigem.Manual.ToString()
            };
        }

        public JobDataMap MergedJobDataMap { get; }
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
        public string FireInstanceId => "fire-integracao";
        public object? Result { get; set; }
        public TimeSpan JobRunTime => TimeSpan.Zero;
        public CancellationToken CancellationToken => CancellationToken.None;

        public void ReportProgress(int progress, string? message)
        {
        }
    }

    private sealed class JobsFalsoIntegracao : IJobAgendadoService
    {
        private readonly JobAgendadoModel _job;

        public JobsFalsoIntegracao(JobAgendadoModel job) => _job = job;

        public Task<JobAgendadoModel> ObterAsync(int id) => Task.FromResult(_job);

        public Task<IReadOnlyList<JobAgendadoModel>> ListarAsync() =>
            Task.FromResult<IReadOnlyList<JobAgendadoModel>>(Array.Empty<JobAgendadoModel>());

        public Task<IReadOnlyDictionary<int, string>> ObterEstadosAsync() =>
            Task.FromResult<IReadOnlyDictionary<int, string>>(new Dictionary<int, string>());

        public Task<ServiceResult<JobAgendadoModel>> SalvarAsync(JobAgendadoModel job, bool inclusao) =>
            Task.FromException<ServiceResult<JobAgendadoModel>>(new NotSupportedException());

        public Task<ServiceResult> ExcluirAsync(int id) =>
            Task.FromException<ServiceResult>(new NotSupportedException());

        public Task<ServiceResult> AlternarAtivoAsync(int id, bool ativo) =>
            Task.FromException<ServiceResult>(new NotSupportedException());

        public Task<JobPainelModel> ObterPainelAsync() => Task.FromResult(new JobPainelModel());
    }

    private sealed class RelatorioFalsoIntegracao : IRelatorioMovimentoService
    {
        public Exception? Falha { get; init; }

        public RelatorioMovimentoData Dados { get; init; } = CriarRelatorio(2);

        public Task<RelatorioMovimentoData> GerarAsync(DateTime dataReferencia, TimeSpan? periodo = null) =>
            Falha is not null
                ? Task.FromException<RelatorioMovimentoData>(Falha)
                : Task.FromResult(Dados);
    }

    private sealed class RendererFalsoIntegracao : IRelatorioMovimentoHtmlRenderer
    {
        public string Renderizar(RelatorioMovimentoData relatorio) => "<html><body>Relatório</body></html>";
    }

    private sealed class EmailFalsoIntegracao : IEmailService
    {
        public Exception? Falha { get; init; }

        public List<string> Envios { get; } = new();

        public Task<ServiceResult> EnviarAsync(
            string destinatario,
            string assunto,
            string corpoHtml,
            CancellationToken cancellationToken = default)
        {
            if (Falha != null)
            {
                return Task.FromException<ServiceResult>(Falha);
            }

            Envios.Add(destinatario);
            return Task.FromResult(ServiceResult.Ok("E-mail enviado."));
        }
    }
}
