using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;
using Xunit;

namespace PaperFlow.Tests;

public class JobAgendadoStartupHostedServiceTests
{
    [Fact]
    public async Task StartAsync_DeveRepararERecuperarComLogsInformativos()
    {
        using var cancellation = new CancellationTokenSource();
        var scheduler = new SchedulerFalso();
        var execucoes = new ExecucoesFalso();
        var logger = new TestLogger<JobAgendadoStartupHostedService>();
        var (service, provider) = CriarServico(scheduler, execucoes, logger);

        using (provider)
        {
            await service.StartAsync(cancellation.Token);
        }

        Assert.Equal(1, scheduler.Reparos);
        Assert.Equal(0, scheduler.Sincronizacoes);
        Assert.Equal(cancellation.Token, scheduler.CancellationTokenRecebido);
        Assert.Equal(1, execucoes.Recuperacoes);
        Assert.Equal(3, logger.Entries.Count);
        Assert.All(logger.Entries, entry => Assert.Equal(LogLevel.Information, entry.Level));

        var mensagens = logger.Entries.Select(entry => entry.Message).ToList();
        Assert.Contains("Reconciliação de jobs iniciada.", mensagens);
        Assert.Contains(mensagens, mensagem => mensagem.StartsWith("Reconciliação de jobs concluída integralmente.", StringComparison.Ordinal));
        Assert.Contains("Recuperação de execuções interrompidas concluída.", mensagens);

        var conclusao = Assert.Single(logger.Entries, entry => entry.Message.Contains("concluída integralmente"));
        Assert.Equal(0, conclusao.Values["FalhasPorItem"]);
        Assert.Equal(0, conclusao.Values["FalhasNaLimpeza"]);
        Assert.Equal(string.Empty, conclusao.Values["ErrosConsultas"]);
    }

    [Fact]
    public async Task StartAsync_QuandoReparoLancaExcecao_DeveRegistrarLogSeguroEPropagar()
    {
        var falha = new InvalidOperationException(
            "segredo",
            new PostgresException("detalhe-secreto", "ERROR", "ERROR", "23505"));
        var scheduler = new SchedulerFalso { Falha = falha };
        var execucoes = new ExecucoesFalso();
        var logger = new TestLogger<JobAgendadoStartupHostedService>();
        var (service, provider) = CriarServico(scheduler, execucoes, logger);

        InvalidOperationException lancada;
        using (provider)
        {
            lancada = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.StartAsync(CancellationToken.None));
        }

        Assert.Same(falha, lancada);
        Assert.Equal(1, scheduler.Reparos);
        Assert.Equal(0, execucoes.Recuperacoes);
        Assert.Contains("Reconciliação de jobs iniciada.", logger.Entries.Select(item => item.Message));

        var entry = Assert.Single(logger.Entries, item => item.Level == LogLevel.Error);
        Assert.Null(entry.Exception);
        Assert.Equal("System.InvalidOperationException", entry.Values["ExceptionType"]);
        Assert.Equal("Npgsql.PostgresException", entry.Values["DatabaseExceptionType"]);
        Assert.Equal("23505", entry.Values["SqlState"]);
        Assert.StartsWith("Falha durante a inicialização dos jobs agendados.", entry.Message);
        Assert.DoesNotContain("segredo", entry.Message);
        Assert.DoesNotContain("detalhe-secreto", entry.Message);
        Assert.DoesNotContain("segredo", entry.Values.Values.OfType<string>());
        Assert.DoesNotContain("detalhe-secreto", entry.Values.Values.OfType<string>());
        Assert.DoesNotContain("concluída", logger.Entries.Select(item => item.Message));
    }

    [Fact]
    public async Task StartAsync_QuandoReparoRetornaErroDeConsulta_DeveInterromperSemRecuperar()
    {
        var scheduler = new SchedulerFalso
        {
            Reparo = new JobSchedulerReparo
            {
                JobsAnalisados = 3,
                ErrosConsultas = new[] { "Banco" }
            }
        };
        var execucoes = new ExecucoesFalso();
        var logger = new TestLogger<JobAgendadoStartupHostedService>();
        var (service, provider) = CriarServico(scheduler, execucoes, logger);

        using (provider)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.StartAsync(CancellationToken.None));
        }

        Assert.Equal(1, scheduler.Reparos);
        Assert.Equal(0, execucoes.Recuperacoes);

        var entry = Assert.Single(
            logger.Entries,
            item => item.Message.StartsWith("Reconciliação de jobs interrompida por falha de consulta.", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal(3, entry.Values["JobsAnalisados"]);
        Assert.Equal("Banco", entry.Values["ErrosConsultas"]);
        Assert.DoesNotContain(
            "concluída integralmente",
            logger.Entries.Select(item => item.Message));
    }

    [Fact]
    public async Task StartAsync_QuandoReparoRetornaFalhaPorItem_DeveRegistrarErroContinuarERecuperar()
    {
        var scheduler = new SchedulerFalso
        {
            Reparo = new JobSchedulerReparo
            {
                JobsAnalisados = 2,
                JobsCriadosOuCorrigidos = 1,
                FalhasPorItem = 1
            }
        };
        var execucoes = new ExecucoesFalso();
        var logger = new TestLogger<JobAgendadoStartupHostedService>();
        var (service, provider) = CriarServico(scheduler, execucoes, logger);

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);
        }

        Assert.Equal(1, execucoes.Recuperacoes);

        var entry = Assert.Single(
            logger.Entries,
            item => item.Message.StartsWith("Reconciliação de jobs concluída com falhas individuais.", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal(1, entry.Values["FalhasPorItem"]);
        Assert.Equal(1, entry.Values["JobsCriadosOuCorrigidos"]);
        Assert.DoesNotContain(
            "concluída integralmente",
            logger.Entries.Select(item => item.Message));
    }

    [Fact]
    public async Task StartAsync_QuandoReparoRetornaFalhaNaLimpeza_DeveRegistrarErroContinuarERecuperar()
    {
        var scheduler = new SchedulerFalso
        {
            Reparo = new JobSchedulerReparo
            {
                RecursosOrfaosIdentificados = 1,
                FalhasNaLimpeza = 1
            }
        };
        var execucoes = new ExecucoesFalso();
        var logger = new TestLogger<JobAgendadoStartupHostedService>();
        var (service, provider) = CriarServico(scheduler, execucoes, logger);

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);
        }

        Assert.Equal(1, execucoes.Recuperacoes);

        var entry = Assert.Single(
            logger.Entries,
            item => item.Message.StartsWith("Reconciliação de jobs concluída com falhas individuais.", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal(1, entry.Values["FalhasNaLimpeza"]);
        Assert.Equal(1, entry.Values["RecursosOrfaosIdentificados"]);
        Assert.DoesNotContain(
            "concluída integralmente",
            logger.Entries.Select(item => item.Message));
    }

    [Fact]
    public async Task StartAsync_QuandoReparoRetornaPendenciaPorExecucao_DeveRegistrarAvisoContinuarERecuperar()
    {
        var scheduler = new SchedulerFalso
        {
            Reparo = new JobSchedulerReparo
            {
                ItensPendentesPorExecucao = 2
            }
        };
        var execucoes = new ExecucoesFalso();
        var logger = new TestLogger<JobAgendadoStartupHostedService>();
        var (service, provider) = CriarServico(scheduler, execucoes, logger);

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);
        }

        Assert.Equal(1, execucoes.Recuperacoes);

        var entry = Assert.Single(
            logger.Entries,
            item => item.Message.StartsWith("Reconciliação de jobs concluída com pendências.", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(2, entry.Values["ItensPendentesPorExecucao"]);
        Assert.DoesNotContain(
            "concluída integralmente",
            logger.Entries.Select(item => item.Message));
    }

    [Fact]
    public async Task StartAsync_QuandoReparoRetornaPreservacaoPorSeguranca_DeveRegistrarAvisoContinuarERecuperar()
    {
        var scheduler = new SchedulerFalso
        {
            Reparo = new JobSchedulerReparo
            {
                RecursosOrfaosIdentificados = 1,
                RecursosOrfaosPendentesDePreservacao = 1
            }
        };
        var execucoes = new ExecucoesFalso();
        var logger = new TestLogger<JobAgendadoStartupHostedService>();
        var (service, provider) = CriarServico(scheduler, execucoes, logger);

        using (provider)
        {
            await service.StartAsync(CancellationToken.None);
        }

        Assert.Equal(1, execucoes.Recuperacoes);

        var entry = Assert.Single(
            logger.Entries,
            item => item.Message.StartsWith("Reconciliação de jobs concluída com pendências.", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(1, entry.Values["RecursosOrfaosPendentesDePreservacao"]);
        Assert.Equal(1, entry.Values["RecursosOrfaosIdentificados"]);
        Assert.DoesNotContain(
            "concluída integralmente",
            logger.Entries.Select(item => item.Message));
    }

    [Fact]
    public async Task StartAsync_QuandoRecuperacaoLancaExcecao_DeveRegistrarLogSeguroEPropagar()
    {
        var falha = new InvalidOperationException(
            "segredo",
            new PostgresException("detalhe-secreto", "ERROR", "ERROR", "23505"));
        var scheduler = new SchedulerFalso();
        var execucoes = new ExecucoesFalso { Falha = falha };
        var logger = new TestLogger<JobAgendadoStartupHostedService>();
        var (service, provider) = CriarServico(scheduler, execucoes, logger);

        InvalidOperationException lancada;
        using (provider)
        {
            lancada = await Assert.ThrowsAsync<InvalidOperationException>(
                () => service.StartAsync(CancellationToken.None));
        }

        Assert.Same(falha, lancada);
        Assert.Equal(1, scheduler.Reparos);
        Assert.Equal(1, execucoes.Recuperacoes);
        Assert.Contains(
            logger.Entries,
            item => item.Message.StartsWith("Reconciliação de jobs concluída integralmente.", StringComparison.Ordinal));

        var entry = Assert.Single(logger.Entries, item => item.Level == LogLevel.Error);
        Assert.Null(entry.Exception);
        Assert.Equal("System.InvalidOperationException", entry.Values["ExceptionType"]);
        Assert.Equal("Npgsql.PostgresException", entry.Values["DatabaseExceptionType"]);
        Assert.Equal("23505", entry.Values["SqlState"]);
        Assert.StartsWith("Falha durante a inicialização dos jobs agendados.", entry.Message);
        Assert.DoesNotContain("segredo", entry.Message);
        Assert.DoesNotContain("detalhe-secreto", entry.Message);
        Assert.DoesNotContain("segredo", entry.Values.Values.OfType<string>());
        Assert.DoesNotContain("detalhe-secreto", entry.Values.Values.OfType<string>());
    }

    private static (JobAgendadoStartupHostedService Servico, ServiceProvider Provider) CriarServico(
        IJobSchedulerService scheduler,
        IJobExecucaoService execucoes,
        TestLogger<JobAgendadoStartupHostedService> logger)
    {
        var servicos = new ServiceCollection();
        servicos.AddSingleton(scheduler);
        servicos.AddSingleton(execucoes);
        var provider = servicos.BuildServiceProvider();

        var servico = new JobAgendadoStartupHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            logger);

        return (servico, provider);
    }

    private sealed class SchedulerFalso : IJobSchedulerService
    {
        public int Reparos { get; private set; }

        public int Sincronizacoes { get; private set; }

        public CancellationToken? CancellationTokenRecebido { get; private set; }

        public Exception? Falha { get; init; }

        public JobSchedulerReparo Reparo { get; init; } = new();

        public Task SincronizarTodosAsync()
        {
            Sincronizacoes++;
            return Task.CompletedTask;
        }

        public Task SincronizarAsync(JobAgendadoModel job) => Task.CompletedTask;

        public Task RemoverAsync(int idJobAgendado) => Task.CompletedTask;

        public Task DispararAgoraAsync(int idJobAgendado) => Task.CompletedTask;

        public Task<IReadOnlyDictionary<int, JobAgendamentoInfo>> ObterAgendamentosAsync(IReadOnlyList<int> ids) =>
            Task.FromResult<IReadOnlyDictionary<int, JobAgendamentoInfo>>(new Dictionary<int, JobAgendamentoInfo>());

        public Task<JobSchedulerDiagnostico> DiagnosticarAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new JobSchedulerDiagnostico());

        public Task<JobSchedulerReparo> RepararAsync(CancellationToken cancellationToken = default)
        {
            Reparos++;
            CancellationTokenRecebido = cancellationToken;
            return Falha is not null
                ? Task.FromException<JobSchedulerReparo>(Falha)
                : Task.FromResult(Reparo);
        }
    }

    private sealed class ExecucoesFalso : IJobExecucaoService
    {
        public int Recuperacoes { get; private set; }

        public Exception? Falha { get; init; }

        public Task<ServiceResult<JobExecucaoModel>> IniciarAsync(
            int idJobAgendado,
            DateTime dataReferencia,
            JobAgendadoOrigem origem,
            string jobTrigger) =>
            Task.FromException<ServiceResult<JobExecucaoModel>>(new NotSupportedException());

        public Task<ServiceResult> ConcluirAsync(int idJobAgendado, JobExecucaoConclusao conclusao) =>
            Task.FromException<ServiceResult>(new NotSupportedException());

        public Task<ServiceResult> FalharAsync(int idJobExecucao, string motivo) =>
            Task.FromException<ServiceResult>(new NotSupportedException());

        public Task<ServiceResult> FalharAsync(int idJobExecucao, JobExecucaoResultado resultado) =>
            Task.FromException<ServiceResult>(new NotSupportedException());

        public Task<ServiceResult> CancelarAsync(int idJobExecucao) =>
            Task.FromException<ServiceResult>(new NotSupportedException());

        public Task<ServiceResult> RegistrarEmailAsync(
            int idJobExecucao,
            string destinatario,
            string assunto,
            JobEmailStatus status,
            string erro) =>
            Task.FromException<ServiceResult>(new NotSupportedException());

        public Task<IReadOnlyList<JobExecucaoModel>> ListarAsync(int idJobAgendado) =>
            Task.FromResult<IReadOnlyList<JobExecucaoModel>>(Array.Empty<JobExecucaoModel>());

        public Task RecuperarExecucoesInterrompidasAsync()
        {
            Recuperacoes++;
            return Falha is not null ? Task.FromException(Falha) : Task.CompletedTask;
        }
    }
}
