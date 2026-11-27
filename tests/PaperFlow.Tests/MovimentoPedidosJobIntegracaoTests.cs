using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;
using Quartz;

namespace PaperFlow.Tests;

public class MovimentoPedidosJobIntegracaoTests : IAsyncLifetime
{
    private SqliteTestDatabase _database = null!;
    private readonly TestAppClock _clock = new();
    private JobExecucaoService _execucoes = null!;
    private int _idJob;
    private static readonly TimeSpan LimiteEspera = TimeSpan.FromSeconds(10);

    public async Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _execucoes = new JobExecucaoService(_database.Factory, _clock);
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

    private static async Task AguardarAsync(Task tarefa, string operacao)
    {
        try
        {
            await tarefa.WaitAsync(LimiteEspera);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"Timeout ao aguardar {operacao}.", ex);
        }
    }

    private static async Task<T> AguardarAsync<T>(Task<T> tarefa, string operacao)
    {
        try
        {
            return await tarefa.WaitAsync(LimiteEspera);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"Timeout ao aguardar {operacao}.", ex);
        }
    }

    private (MovimentoPedidosJob Job, ContextoJobFalso Contexto, EmailFalsoIntegracao Email) CriarJob(
        RelatorioFalsoIntegracao? relatorio = null,
        EmailFalsoIntegracao? email = null)
    {
        email ??= new EmailFalsoIntegracao();
        var (job, _) = CriarJobCom(_execucoes, email, relatorio);
        return (job, new ContextoJobFalso(_idJob), email);
    }

    private (MovimentoPedidosJob Job, TestLogger<MovimentoPedidosJob> Logger) CriarJobCom(
        JobExecucaoService execucoes,
        IEmailService email,
        RelatorioFalsoIntegracao? relatorio = null)
    {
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
        var logger = new TestLogger<MovimentoPedidosJob>();
        var workflow = new MovimentoPedidosWorkflowService(
            jobs,
            execucoes,
            relatorio,
            new RendererFalsoIntegracao(),
            email);
        var job = new MovimentoPedidosJob(workflow, logger);
        return (job, logger);
    }

    private static SmtpEmailService CriarSmtp(int porta) =>
        new(Options.Create(new EmailOptions
        {
            Host = "127.0.0.1",
            Port = porta,
            UseSsl = false,
            UseStartTls = false,
            Remetente = "remetente@exemplo.local",
            NomeRemetente = "PaperFlow",
            TimeoutSegundos = 30
        }));

    private static SmtpEmailService CriarSmtpComFalha(int porta) =>
        new(Options.Create(new EmailOptions
        {
            Host = "127.0.0.1",
            Port = porta,
            UseSsl = false,
            UseStartTls = false,
            Remetente = "remetente@exemplo.local",
            NomeRemetente = "PaperFlow",
            TimeoutSegundos = 5
        }));

    private JobExecucaoService CriarServicoComFalhaNoCancelamento(Exception falha) =>
        new(
            new FabricaComInterceptador(
                _database.Options,
                new InterceptadorAtualizacaoExecucao { Falha = falha }),
            _clock);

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
    public async Task Execute_ReentregaMesmaReferencia_DeveSerIdempotente()
    {
        var hoje = PaperFlowTime.Now.Date;
        var trigger = TriggerBuilder.Create()
            .WithIdentity($"reentrega-{Guid.NewGuid():N}", "integracao")
            .WithCronSchedule("0 0 8 * * ?")
            .Build();
        var (job, _, email) = CriarJob();
        var primeiraEntrega = new ContextoJobFalso(_idJob, JobAgendadoOrigem.Agendado, trigger);
        var reentrega = new ContextoJobFalso(_idJob, JobAgendadoOrigem.Agendado, trigger);

        await job.Execute(primeiraEntrega, CancellationToken.None);

        var erro = await Record.ExceptionAsync(
            () => job.Execute(reentrega, CancellationToken.None).AsTask());

        Assert.Null(erro);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(hoje, execucao.DataReferencia);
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
        Assert.Single(email.Envios);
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
    public async Task Execute_FalhaSmtpReal_DevePersistirErroSeguroESemSucesso()
    {
        await using var servidor = new ServidorSmtpComFalha();
        var segredo = ServidorSmtpComFalha.Segredo;
        var (job, _) = CriarJobCom(_execucoes, CriarSmtpComFalha(servidor.Porta));
        var contexto = new ContextoJobFalso(_idJob);

        var lancada = await Assert.ThrowsAsync<JobExecutionException>(
            () => AguardarAsync(job.Execute(contexto, CancellationToken.None).AsTask(), "execução com falha SMTP"));

        Assert.Equal("Não foi possível enviar o e-mail.", lancada.Message);
        Assert.Null(lancada.InnerException);
        Assert.DoesNotContain(segredo, lancada.Message);

        var execucao = Assert.Single(await AguardarAsync(ListarAsync(), "listagem de execuções"));
        Assert.Equal(JobExecucaoStatus.Falhou, execucao.Status);
        Assert.False(execucao.EnviouEmail);
        Assert.Equal("Não foi possível enviar o e-mail.", execucao.Resultado);
        Assert.Null(execucao.ErroDetalhes);
        Assert.NotNull(execucao.FinalizadoEm);
        Assert.NotNull(execucao.DuracaoSegundos);
        var registro = Assert.Single(execucao.Emails);
        Assert.Equal(JobEmailStatus.Falhou, registro.Status);
        Assert.Equal("destino@example.com", registro.Destinatario);
        Assert.Equal("Não foi possível enviar o e-mail.", registro.Erro);
        Assert.DoesNotContain(segredo, registro.Erro);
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

    [Fact]
    public async Task Execute_CancelamentoDuranteEnvioSmtpReal_DevePersistirCanceladoSemHistoricoDeFalha()
    {
        await using var servidor = new ServidorSmtpBloqueante();
        var (job, _) = CriarJobCom(_execucoes, CriarSmtp(servidor.Porta));
        using var cancellation = new CancellationTokenSource();
        var tarefa = job.Execute(new ContextoJobFalso(_idJob), cancellation.Token).AsTask();

        await AguardarAsync(servidor.MailFromRecebido, "comando MAIL FROM do SMTP");
        cancellation.Cancel();

        var lancada = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => tarefa.WaitAsync(LimiteEspera));
        Assert.True(cancellation.IsCancellationRequested);

        var execucao = Assert.Single(await AguardarAsync(ListarAsync(), "listagem de execuções"));
        Assert.Equal(JobExecucaoStatus.Cancelado, execucao.Status);
        Assert.Equal("Execução cancelada.", execucao.Resultado);
        Assert.Null(execucao.ErroDetalhes);
        Assert.NotNull(execucao.FinalizadoEm);
        Assert.Empty(execucao.Emails);
    }

    [Fact]
    public async Task Execute_FalhaAoPersistirCancelamento_DeveManterExecutandoEPreservarExcecaoOriginal()
    {
        const string segredo = "segredo técnico";
        var servico = CriarServicoComFalhaNoCancelamento(new SqliteException(segredo, 1));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var falha = new OperationCanceledException("cancelamento solicitado", cancellation.Token);
        var (job, logger) = CriarJobCom(servico, new EmailFalsoIntegracao { Falha = falha });

        var lancada = await Assert.ThrowsAsync<OperationCanceledException>(
            () => AguardarAsync(job.Execute(new ContextoJobFalso(_idJob), cancellation.Token).AsTask(), "execução do job"));

        Assert.Same(falha, lancada);
        var execucao = Assert.Single(await AguardarAsync(ListarAsync(), "listagem de execuções"));
        Assert.Equal(JobExecucaoStatus.Executando, execucao.Status);
        Assert.Equal("Execução iniciada.", execucao.Resultado);
        Assert.Null(execucao.FinalizadoEm);
        Assert.Null(execucao.DuracaoSegundos);
        Assert.Null(execucao.ErroDetalhes);
        Assert.Empty(execucao.Emails);
        var erro = Assert.Single(logger.Entries, item => item.Level == LogLevel.Error);
        Assert.Contains("Cancelamento", erro.Values["Categoria"]?.ToString() ?? string.Empty);
        Assert.Equal(typeof(SqliteException).FullName, erro.Values["ExceptionType"]?.ToString());
        Assert.DoesNotContain(segredo, erro.Message);
        Assert.All(erro.Values.Values, valor => Assert.DoesNotContain(segredo, valor?.ToString() ?? string.Empty));
    }

    [Fact]
    public async Task RecuperacaoAposFalhaAoPersistirCancelamento_DeveLiberarNovaExecucao()
    {
        const string segredo = "segredo técnico";
        var trigger = TriggerBuilder.Create()
            .WithIdentity($"recuperacao-{Guid.NewGuid():N}", "integracao")
            .WithCronSchedule("0 0 8 * * ?")
            .Build();
        var contexto = new ContextoJobFalso(_idJob, JobAgendadoOrigem.Agendado, trigger);
        var servico = CriarServicoComFalhaNoCancelamento(new SqliteException(segredo, 1));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var falha = new OperationCanceledException("cancelamento solicitado", cancellation.Token);
        var (jobCancelado, _) = CriarJobCom(servico, new EmailFalsoIntegracao { Falha = falha });

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => AguardarAsync(jobCancelado.Execute(contexto, cancellation.Token).AsTask(), "execução cancelada do job"));

        var emailSemEnvio = new EmailFalsoIntegracao();
        var (jobNovo, _) = CriarJobCom(_execucoes, emailSemEnvio);
        await AguardarAsync(jobNovo.Execute(contexto, CancellationToken.None).AsTask(), "reentrega durante execução pendente");

        var presa = Assert.Single(await AguardarAsync(ListarAsync(), "listagem de execuções"));
        Assert.Equal(JobExecucaoStatus.Executando, presa.Status);
        Assert.Empty(emailSemEnvio.Envios);

        _clock.Now = _clock.Now.AddHours(2);
        await AguardarAsync(_execucoes.RecuperarExecucoesInterrompidasAsync(), "recuperação de execuções interrompidas");
        var recuperada = Assert.Single(await AguardarAsync(ListarAsync(), "listagem após recuperação"));
        Assert.Equal(JobExecucaoStatus.Falhou, recuperada.Status);
        Assert.Equal("Execução interrompida pela aplicação.", recuperada.ErroDetalhes);
        Assert.Equal("A execução falhou.", recuperada.Resultado);
        Assert.NotNull(recuperada.FinalizadoEm);
        Assert.NotNull(recuperada.DuracaoSegundos);

        var emailDepois = new EmailFalsoIntegracao();
        var (jobDepois, _) = CriarJobCom(_execucoes, emailDepois);
        await AguardarAsync(jobDepois.Execute(contexto, CancellationToken.None).AsTask(), "execução após recuperação");

        var finais = await AguardarAsync(ListarAsync(), "listagem final");
        Assert.Equal(2, finais.Count);
        Assert.Single(finais, item => item.Status == JobExecucaoStatus.Concluido);
        Assert.Single(emailDepois.Envios);
    }

    private sealed class ContextoJobFalso : IJobExecutionContext
    {
        private readonly ITrigger? _trigger;

        public ContextoJobFalso(
            int idJobAgendado,
            JobAgendadoOrigem origem = JobAgendadoOrigem.Manual,
            ITrigger? trigger = null)
        {
            _trigger = trigger;
            MergedJobDataMap = new JobDataMap
            {
                [JobConstants.IdJobAgendadoKey] = idJobAgendado,
                [JobConstants.OrigemKey] = origem.ToString()
            };
        }

        public JobDataMap MergedJobDataMap { get; }
        public IScheduler Scheduler => null!;
        public ITrigger Trigger => _trigger!;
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

    private sealed class JobsFalsoIntegracao : IJobAgendadoConsulta
    {
        private readonly JobAgendadoModel _job;

        public JobsFalsoIntegracao(JobAgendadoModel job) => _job = job;

        public Task<JobAgendadoModel> ObterAsync(int id) => Task.FromResult(_job);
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

    private sealed class ServidorSmtpComFalha : IAsyncDisposable
    {
        public const string Segredo = "segredo-smtp-nao-deve-vazar";

        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _cancelamento = new();
        private readonly Task _servidor;

        public ServidorSmtpComFalha()
        {
            _listener.Start();
            Porta = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _servidor = EscutarAsync();
        }

        public int Porta { get; }

        public async ValueTask DisposeAsync()
        {
            await _cancelamento.CancelAsync();
            _listener.Stop();

            try
            {
                await _servidor;
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }

            _cancelamento.Dispose();
        }

        private async Task EscutarAsync()
        {
            try
            {
                while (!_cancelamento.IsCancellationRequested)
                {
                    using var cliente = await _listener.AcceptTcpClientAsync(_cancelamento.Token);
                    await AtenderAsync(cliente);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private async Task AtenderAsync(TcpClient cliente)
        {
            using (cliente)
            {
                await using var fluxo = cliente.GetStream();
                using var leitor = new StreamReader(fluxo, Encoding.ASCII, false, 1024, leaveOpen: true);
                using var escritor = new StreamWriter(fluxo, new UTF8Encoding(false), 1024, leaveOpen: true)
                {
                    AutoFlush = true,
                    NewLine = "\r\n"
                };

                await escritor.WriteLineAsync("220 localhost SMTP local");
                while (await leitor.ReadLineAsync() is { } linha)
                {
                    if (linha.StartsWith("EHLO", StringComparison.OrdinalIgnoreCase) ||
                        linha.StartsWith("HELO", StringComparison.OrdinalIgnoreCase))
                    {
                        await escritor.WriteLineAsync("250-localhost");
                        await escritor.WriteLineAsync("250 SIZE 10000000");
                    }
                    else if (linha.StartsWith("MAIL FROM", StringComparison.OrdinalIgnoreCase))
                    {
                        await escritor.WriteLineAsync($"550 5.7.1 falha controlada: {Segredo}");
                        return;
                    }
                    else if (linha.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase))
                    {
                        await escritor.WriteLineAsync("221 Bye");
                        return;
                    }
                    else
                    {
                        await escritor.WriteLineAsync("250 OK");
                    }
                }
            }
        }
    }

    private sealed class ServidorSmtpBloqueante : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _cancelamento = new();
        private readonly TaskCompletionSource _mailFromRecebido = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _liberar = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Task _servidor;

        public ServidorSmtpBloqueante()
        {
            _listener.Start();
            Porta = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _servidor = EscutarAsync();
        }

        public int Porta { get; }

        public Task MailFromRecebido => _mailFromRecebido.Task;

        public async ValueTask DisposeAsync()
        {
            _liberar.TrySetResult();
            await _cancelamento.CancelAsync();
            _listener.Stop();
            await AguardarAsync(_servidor, "servidor SMTP falso");
            _cancelamento.Dispose();
        }

        private async Task EscutarAsync()
        {
            try
            {
                while (!_cancelamento.IsCancellationRequested)
                {
                    using var cliente = await _listener.AcceptTcpClientAsync(_cancelamento.Token);
                    await AtenderAsync(cliente);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private async Task AtenderAsync(TcpClient cliente)
        {
            using (cliente)
            {
                await using var fluxo = cliente.GetStream();
                using var leitor = new StreamReader(fluxo, Encoding.ASCII, false, 1024, leaveOpen: true);
                using var escritor = new StreamWriter(fluxo, new UTF8Encoding(false), 1024, leaveOpen: true)
                {
                    AutoFlush = true,
                    NewLine = "\r\n"
                };
                await escritor.WriteLineAsync("220 localhost SMTP local");
                var dados = false;
                while (await leitor.ReadLineAsync() is { } linha)
                {
                    if (dados)
                    {
                        if (linha == ".")
                        {
                            dados = false;
                            await escritor.WriteLineAsync("250 OK");
                        }

                        continue;
                    }

                    if (linha.StartsWith("EHLO", StringComparison.OrdinalIgnoreCase) ||
                        linha.StartsWith("HELO", StringComparison.OrdinalIgnoreCase))
                    {
                        await escritor.WriteLineAsync("250-localhost");
                        await escritor.WriteLineAsync("250 SIZE 10000000");
                    }
                    else if (linha.StartsWith("MAIL FROM", StringComparison.OrdinalIgnoreCase))
                    {
                        _mailFromRecebido.TrySetResult();
                        try
                        {
                            await _liberar.Task.WaitAsync(_cancelamento.Token);
                        }
                        catch (OperationCanceledException)
                        {
                        }

                        return;
                    }
                    else if (linha.StartsWith("RCPT TO", StringComparison.OrdinalIgnoreCase))
                    {
                        await escritor.WriteLineAsync("250 OK");
                    }
                    else if (linha.StartsWith("DATA", StringComparison.OrdinalIgnoreCase))
                    {
                        dados = true;
                        await escritor.WriteLineAsync("354 Envie os dados e termine com ponto");
                    }
                    else if (linha.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase))
                    {
                        await escritor.WriteLineAsync("221 Bye");
                        return;
                    }
                    else
                    {
                        await escritor.WriteLineAsync("250 OK");
                    }
                }
            }
        }
    }
}
