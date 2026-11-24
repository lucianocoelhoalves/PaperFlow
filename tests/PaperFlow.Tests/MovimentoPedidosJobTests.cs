using Microsoft.Extensions.Logging;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;
using Quartz;

namespace PaperFlow.Tests;

public class MovimentoPedidosJobTests
{
    private const string MensagemRelatorio = "Não foi possível gerar o relatório de movimentação.";
    private const string MensagemEmail = "Não foi possível enviar o e-mail.";
    private const string MensagemConclusao = "Não foi possível registrar a conclusão da execução.";
    private const string MensagemInicio = "Não foi possível iniciar a execução do job.";
    private const string MensagemCancelamento = "Execução cancelada.";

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

    private static JobAgendadoModel CriarAgendado(bool enviarSemMovimentacao = true) => new()
    {
        IdJobAgendado = 123,
        Nome = "Job de teste",
        Email = "destino@example.com",
        Tipo = JobAgendadoTipo.MovimentoPedidos,
        Frequencia = JobAgendadoFrequencia.Intervalo,
        IntervaloMinutos = 15,
        EnviarSemMovimentacao = enviarSemMovimentacao
    };

    private static (
        MovimentoPedidosJob Job,
        ContextoFalso Contexto,
        ExecucoesFalso Execucoes,
        EmailFalso Email,
        TestLogger<MovimentoPedidosJob> Logger) CriarJob(
            ExecucoesFalso? execucoes = null,
            JobsFalso? jobs = null,
            RelatorioFalso? relatorio = null,
            EmailFalso? email = null)
    {
        execucoes ??= new ExecucoesFalso();
        jobs ??= new JobsFalso { Job = CriarAgendado() };
        relatorio ??= new RelatorioFalso();
        email ??= new EmailFalso();
        var logger = new TestLogger<MovimentoPedidosJob>();

        var job = new MovimentoPedidosJob(jobs, execucoes, relatorio, new RendererFalso(), email, logger);
        return (job, new ContextoFalso(), execucoes, email, logger);
    }

    [Fact]
    public async Task Execute_Sucesso_DeveRegistrarEmailEConcluir()
    {
        var (job, contexto, execucoes, email, _) = CriarJob();

        await job.Execute(contexto, CancellationToken.None);

        Assert.Empty(execucoes.Falhas);
        var registro = Assert.Single(execucoes.Emails);
        Assert.Equal("destino@example.com", registro.Destinatario);
        Assert.Equal(JobEmailStatus.Enviado, registro.Status);
        Assert.Single(email.Envios);
        var conclusao = Assert.Single(execucoes.Conclusoes);
        Assert.Equal(2, conclusao.QuantidadePedidos);
        Assert.Equal(4, conclusao.Pacotes);
        Assert.Equal(21, conclusao.ValorTotal);
        Assert.True(conclusao.EnviouEmail);
        Assert.Equal("Relatório enviado com 2 pedido(s).", conclusao.Resultado);
    }

    [Fact]
    public async Task Execute_FalhaNaGeracaoDoRelatorio_DevePersistirClassificacaoESinalizarQuartz()
    {
        var falha = new InvalidOperationException("segredo técnico");
        var (job, contexto, execucoes, _, _) = CriarJob(
            relatorio: new RelatorioFalso { Falha = falha });

        var lancada = await Assert.ThrowsAsync<JobExecutionException>(
            () => job.Execute(contexto, CancellationToken.None).AsTask());

        Assert.Equal(MensagemRelatorio, lancada.Message);
        Assert.Same(falha, lancada.InnerException);
        Assert.False(lancada.RefireImmediately);
        Assert.False(lancada.UnscheduleFiringTrigger);
        Assert.False(lancada.UnscheduleAllTriggers);
        Assert.DoesNotContain("segredo técnico", lancada.Message);
        var persistida = Assert.Single(execucoes.Falhas);
        Assert.Equal(JobExecucaoResultadoCategoria.Relatorio, persistida.Categoria);
        Assert.Equal(MensagemRelatorio, persistida.MensagemSegura);
        Assert.Empty(execucoes.Conclusoes);
    }

    [Fact]
    public async Task Execute_FalhaSecundariaComResultadoNegativo_DevePreservarOriginalELogarSeguro()
    {
        var falha = new InvalidOperationException("segredo original");
        var execucoes = new ExecucoesFalso
        {
            FalharResultado = ServiceResult.Fail("detalhe técnico secundário")
        };
        var (job, contexto, _, _, logger) = CriarJob(
            execucoes: execucoes,
            relatorio: new RelatorioFalso { Falha = falha });

        var lancada = await Assert.ThrowsAsync<JobExecutionException>(
            () => job.Execute(contexto, CancellationToken.None).AsTask());

        Assert.Same(falha, lancada.InnerException);
        Assert.Single(execucoes.Falhas);
        var entrada = Assert.Single(logger.Entries, item => item.Level == LogLevel.Error);
        Assert.Null(entrada.Exception);
        Assert.Contains("Falha secundária", entrada.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("segredo original", entrada.Message);
        Assert.DoesNotContain("detalhe técnico secundário", entrada.Message);
    }

    [Fact]
    public async Task Execute_FalharAsyncLancaExcecao_DevePreservarOriginalELogarCamposSeguros()
    {
        var falha = new InvalidOperationException("segredo original");
        var execucoes = new ExecucoesFalso
        {
            FalharExcecao = new InvalidOperationException("segredo secundário")
        };
        var (job, contexto, _, _, logger) = CriarJob(
            execucoes: execucoes,
            relatorio: new RelatorioFalso { Falha = falha });

        var lancada = await Assert.ThrowsAsync<JobExecutionException>(
            () => job.Execute(contexto, CancellationToken.None).AsTask());

        Assert.Same(falha, lancada.InnerException);
        var entrada = Assert.Single(logger.Entries, item => item.Level == LogLevel.Error);
        Assert.Null(entrada.Exception);
        Assert.Equal("System.InvalidOperationException", entrada.Values["ExceptionType"]);
        Assert.DoesNotContain("segredo original", entrada.Message);
        Assert.DoesNotContain("segredo secundário", entrada.Message);
        Assert.DoesNotContain("segredo secundário", entrada.Values.Values.OfType<string>());
    }

    [Fact]
    public async Task Execute_ConclusaoFalhaEFalhaPosteriorFalha_DeveSinalizarSemDuplicarRegistro()
    {
        var execucoes = new ExecucoesFalso
        {
            ConcluirResultado = ServiceResult.Fail("falha técnica na conclusão"),
            FalharResultado = ServiceResult.Fail("falha técnica no registro")
        };
        var (job, contexto, _, _, logger) = CriarJob(execucoes: execucoes);

        var lancada = await Assert.ThrowsAsync<JobExecutionException>(
            () => job.Execute(contexto, CancellationToken.None).AsTask());

        Assert.Equal(MensagemConclusao, lancada.Message);
        Assert.False(lancada.RefireImmediately);
        Assert.Single(execucoes.Conclusoes);
        var persistida = Assert.Single(execucoes.Falhas);
        Assert.Equal(JobExecucaoResultadoCategoria.Persistencia, persistida.Categoria);
        Assert.Equal(MensagemConclusao, persistida.MensagemSegura);
        Assert.Contains(logger.Entries, item =>
            item.Level == LogLevel.Error && item.Message.Contains("Falha secundária", StringComparison.Ordinal));
        Assert.DoesNotContain("falha técnica", logger.Entries.Select(item => item.Message));
    }

    [Fact]
    public async Task Execute_RegistroDeEmailFalha_DeveEvitarSegundaFalhaESinalizarErroDeEmail()
    {
        var execucoes = new ExecucoesFalso
        {
            RegistrarEmailResultado = ServiceResult.Fail("detalhe técnico do registro")
        };
        var email = new EmailFalso
        {
            Resultado = ServiceResult.Fail("MailKit 535 segredo de autenticação")
        };
        var (job, contexto, _, _, logger) = CriarJob(execucoes: execucoes, email: email);

        var lancada = await Assert.ThrowsAsync<JobExecutionException>(
            () => job.Execute(contexto, CancellationToken.None).AsTask());

        Assert.Equal(MensagemEmail, lancada.Message);
        Assert.Empty(execucoes.Falhas);
        var registro = Assert.Single(execucoes.Emails);
        Assert.Equal(JobEmailStatus.Falhou, registro.Status);
        Assert.Contains(logger.Entries, item =>
            item.Level == LogLevel.Error && item.Message.Contains("Falha secundária", StringComparison.Ordinal));
        Assert.DoesNotContain("segredo de autenticação", lancada.Message);
        Assert.DoesNotContain("MailKit", logger.Entries.Select(item => item.Message));
    }

    [Fact]
    public async Task Execute_FalhaNoEnvioComRegistroSucesso_DeveSinalizarSemRegistrarSegundaFalha()
    {
        var email = new EmailFalso
        {
            Resultado = ServiceResult.Fail("segredo SMTP")
        };
        var (job, contexto, execucoes, _, _) = CriarJob(email: email);

        var lancada = await Assert.ThrowsAsync<JobExecutionException>(
            () => job.Execute(contexto, CancellationToken.None).AsTask());

        Assert.Equal(MensagemEmail, lancada.Message);
        Assert.Empty(execucoes.Falhas);
        Assert.Empty(execucoes.Conclusoes);
        var registro = Assert.Single(execucoes.Emails);
        Assert.Equal(JobEmailStatus.Falhou, registro.Status);
        Assert.DoesNotContain("segredo SMTP", lancada.Message);
    }

    [Fact]
    public async Task Execute_DuplicidadeEsperada_NaoDeveSinalizarFalhaAoQuartz()
    {
        var execucoes = new ExecucoesFalso
        {
            IniciarResultado = ServiceResult<JobExecucaoModel>.Fail(JobExecucaoResultado.MensagemDuplicidade)
        };
        var (job, contexto, _, _, logger) = CriarJob(execucoes: execucoes);

        await job.Execute(contexto, CancellationToken.None);

        Assert.Empty(execucoes.Falhas);
        Assert.Empty(execucoes.Conclusoes);
        Assert.Empty(execucoes.Emails);
        Assert.Contains(logger.Entries, item =>
            item.Message.Contains("idempotente", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Execute_FalhaDeInicializacao_NaoDeveRetornarSilenciosamente()
    {
        var execucoes = new ExecucoesFalso
        {
            IniciarResultado = ServiceResult<JobExecucaoModel>.Fail(MensagemInicio)
        };
        var (job, contexto, _, _, _) = CriarJob(execucoes: execucoes);

        var lancada = await Assert.ThrowsAsync<JobExecutionException>(
            () => job.Execute(contexto, CancellationToken.None).AsTask());

        Assert.Equal(MensagemInicio, lancada.Message);
        Assert.Equal(1, execucoes.Inicios);
        Assert.Equal(0, execucoes.FalhasLegadas);
        Assert.Empty(execucoes.Falhas);
        Assert.Empty(execucoes.Conclusoes);
        Assert.Empty(execucoes.Emails);
    }

    [Fact]
    public async Task Execute_CancelamentoComTokenCancelado_DevePersistirCanceladoSemSinalizarFalhaAoQuartz()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var email = new EmailFalso
        {
            Falha = new OperationCanceledException("cancelamento solicitado", cancellation.Token)
        };
        var (job, contexto, execucoes, _, logger) = CriarJob(email: email);

        var lancada = await Assert.ThrowsAsync<OperationCanceledException>(
            () => job.Execute(contexto, cancellation.Token).AsTask());

        Assert.Same(email.Falha, lancada);
        Assert.Equal(10, Assert.Single(execucoes.Cancelamentos));
        Assert.Empty(execucoes.Falhas);
        Assert.Empty(execucoes.Conclusoes);
        Assert.DoesNotContain(logger.Entries, item => item.Level == LogLevel.Error);
        Assert.Contains(logger.Entries, item =>
            item.Message.Contains("cancelada e registrada sem sinalização de falha operacional", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Execute_CancelamentoComPersistenciaNegativa_DeveLogarFalhaSecundariaSemFalhaOperacional()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var execucoes = new ExecucoesFalso
        {
            CancelarResultado = ServiceResult.Fail("detalhe técnico do cancelamento")
        };
        var email = new EmailFalso
        {
            Falha = new OperationCanceledException("cancelamento solicitado", cancellation.Token)
        };
        var (job, contexto, _, _, logger) = CriarJob(execucoes: execucoes, email: email);

        var lancada = await Assert.ThrowsAsync<OperationCanceledException>(
            () => job.Execute(contexto, cancellation.Token).AsTask());

        Assert.Same(email.Falha, lancada);
        Assert.Single(execucoes.Cancelamentos);
        Assert.Empty(execucoes.Falhas);
        var entrada = Assert.Single(logger.Entries, item => item.Level == LogLevel.Error);
        Assert.Null(entrada.Exception);
        Assert.Equal(JobExecucaoResultadoCategoria.Cancelamento, Assert.IsType<JobExecucaoResultadoCategoria>(entrada.Values["Categoria"]));
        Assert.DoesNotContain("detalhe técnico do cancelamento", entrada.Message);
    }

    [Fact]
    public async Task Execute_CancelamentoComExcecaoNaPersistencia_DevePreservarOriginalELogarCamposSeguros()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var execucoes = new ExecucoesFalso
        {
            CancelarExcecao = new InvalidOperationException("segredo secundário")
        };
        var falha = new OperationCanceledException("cancelamento solicitado", cancellation.Token);
        var email = new EmailFalso { Falha = falha };
        var (job, contexto, _, _, logger) = CriarJob(execucoes: execucoes, email: email);

        var lancada = await Assert.ThrowsAsync<OperationCanceledException>(
            () => job.Execute(contexto, cancellation.Token).AsTask());

        Assert.Same(falha, lancada);
        Assert.Single(execucoes.Cancelamentos);
        var entrada = Assert.Single(logger.Entries, item => item.Level == LogLevel.Error);
        Assert.Null(entrada.Exception);
        Assert.Equal("System.InvalidOperationException", entrada.Values["ExceptionType"]);
        Assert.DoesNotContain("segredo secundário", entrada.Message);
        Assert.DoesNotContain("segredo secundário", entrada.Values.Values.OfType<string>());
    }

    [Fact]
    public async Task Execute_OperationCanceledExceptionSemTokenCancelado_DeveRegistrarFalhaOperacional()
    {
        var email = new EmailFalso
        {
            Falha = new OperationCanceledException("cancelamento sem token")
        };
        var (job, contexto, execucoes, _, _) = CriarJob(email: email);

        var lancada = await Assert.ThrowsAsync<JobExecutionException>(
            () => job.Execute(contexto, CancellationToken.None).AsTask());

        Assert.Equal(MensagemEmail, lancada.Message);
        Assert.Same(email.Falha, lancada.InnerException);
        Assert.Empty(execucoes.Cancelamentos);
        Assert.Single(execucoes.Falhas);
        Assert.Equal(JobExecucaoResultadoCategoria.Email, execucoes.Falhas[0].Categoria);
    }

    [Fact]
    public async Task Execute_SemMovimentacaoSemEnvio_DeveConcluirSemRegistrarEmail()
    {
        var jobs = new JobsFalso { Job = CriarAgendado(enviarSemMovimentacao: false) };
        var relatorio = new RelatorioFalso { Dados = CriarRelatorio(0) };
        var (job, contexto, execucoes, _, _) = CriarJob(jobs: jobs, relatorio: relatorio);

        await job.Execute(contexto, CancellationToken.None);

        var conclusao = Assert.Single(execucoes.Conclusoes);
        Assert.Equal(
            "Sem movimentação no período; e-mail não enviado conforme configuração.",
            conclusao.Resultado);
        Assert.Empty(execucoes.Falhas);
        Assert.Empty(execucoes.Emails);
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

    private sealed class JobsFalso : IJobAgendadoService
    {
        public JobAgendadoModel? Job { get; init; }

        public Task<JobAgendadoModel> ObterAsync(int id) =>
            Task.FromResult(Job ?? null!);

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

    private sealed class RelatorioFalso : IRelatorioMovimentoService
    {
        public Exception? Falha { get; init; }

        public RelatorioMovimentoData Dados { get; init; } = CriarRelatorio(2);

        public Task<RelatorioMovimentoData> GerarAsync(DateTime dataReferencia, TimeSpan? periodo = null) =>
            Falha is not null
                ? Task.FromException<RelatorioMovimentoData>(Falha)
                : Task.FromResult(Dados);
    }

    private sealed class RendererFalso : IRelatorioMovimentoHtmlRenderer
    {
        public string Renderizar(RelatorioMovimentoData relatorio) => "<html><body>Relatório</body></html>";
    }

    private sealed class EmailFalso : IEmailService
    {
        public Exception? Falha { get; init; }

        public ServiceResult Resultado { get; init; } = ServiceResult.Ok("E-mail enviado.");

        public List<(string Destinatario, string Assunto, string Corpo, CancellationToken Token)> Envios { get; } = new();

        public Task<ServiceResult> EnviarAsync(
            string destinatario,
            string assunto,
            string corpoHtml,
            CancellationToken cancellationToken = default)
        {
            Envios.Add((destinatario, assunto, corpoHtml, cancellationToken));
            return Falha is not null
                ? Task.FromException<ServiceResult>(Falha)
                : Task.FromResult(Resultado);
        }
    }

    private sealed class ExecucoesFalso : IJobExecucaoService
    {
        public ServiceResult<JobExecucaoModel> IniciarResultado { get; init; } =
            ServiceResult<JobExecucaoModel>.Ok(new JobExecucaoModel { IdJobExecucao = 10 });

        public ServiceResult ConcluirResultado { get; init; } = ServiceResult.Ok("Concluído.");

        public ServiceResult FalharResultado { get; init; } = ServiceResult.Ok("Falha registrada.");

        public ServiceResult RegistrarEmailResultado { get; init; } = ServiceResult.Ok("E-mail registrado.");

        public ServiceResult CancelarResultado { get; init; } = ServiceResult.Ok(MensagemCancelamento);

        public Exception? FalharExcecao { get; init; }

        public Exception? CancelarExcecao { get; init; }

        public int Inicios { get; private set; }

        public int FalhasLegadas { get; private set; }

        public List<JobExecucaoResultado> Falhas { get; } = new();

        public List<JobExecucaoConclusao> Conclusoes { get; } = new();

        public List<int> Cancelamentos { get; } = new();

        public List<(string Destinatario, string Assunto, JobEmailStatus Status, string Erro)> Emails { get; } = new();

        public Task<ServiceResult<JobExecucaoModel>> IniciarAsync(
            int idJobAgendado,
            DateTime dataReferencia,
            JobAgendadoOrigem origem,
            string jobTrigger)
        {
            Inicios++;
            return Task.FromResult(IniciarResultado);
        }

        public Task<ServiceResult> ConcluirAsync(int idJobExecucao, JobExecucaoConclusao conclusao)
        {
            Conclusoes.Add(conclusao);
            return Task.FromResult(ConcluirResultado);
        }

        public Task<ServiceResult> FalharAsync(int idJobExecucao, string motivo)
        {
            FalhasLegadas++;
            return Task.FromException<ServiceResult>(new NotSupportedException("Contrato legado não deve ser usado."));
        }

        public Task<ServiceResult> FalharAsync(int idJobExecucao, JobExecucaoResultado resultado)
        {
            Falhas.Add(resultado);
            return FalharExcecao is not null
                ? Task.FromException<ServiceResult>(FalharExcecao)
                : Task.FromResult(FalharResultado);
        }

        public Task<ServiceResult> CancelarAsync(int idJobExecucao)
        {
            Cancelamentos.Add(idJobExecucao);
            return CancelarExcecao is not null
                ? Task.FromException<ServiceResult>(CancelarExcecao)
                : Task.FromResult(CancelarResultado);
        }

        public Task<ServiceResult> RegistrarEmailAsync(
            int idJobExecucao,
            string destinatario,
            string assunto,
            JobEmailStatus status,
            string erro)
        {
            Emails.Add((destinatario, assunto, status, erro));
            return Task.FromResult(RegistrarEmailResultado);
        }

        public Task<IReadOnlyList<JobExecucaoModel>> ListarAsync(int idJobAgendado) =>
            Task.FromResult<IReadOnlyList<JobExecucaoModel>>(Array.Empty<JobExecucaoModel>());

        public Task RecuperarExecucoesInterrompidasAsync() => Task.CompletedTask;
    }
}
