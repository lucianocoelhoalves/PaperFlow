using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;

namespace PaperFlow.Tests;

public class JobExecucaoTransicoesConcorrentesTests : IAsyncLifetime
{
    private static readonly TimeSpan LimiteEspera = TimeSpan.FromSeconds(10);

    private SqliteTestDatabase _database = null!;
    private readonly TestAppClock _clock = new();
    private JobExecucaoService _servico = null!;
    private int _idJob;

    public async Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _servico = new JobExecucaoService(_database.Factory, _clock);
        await _database.SeedAsync(new JobAgendadoModel
        {
            Nome = "Job de concorrência",
            Email = "teste@example.com"
        });
        await IdJobAsync();
    }

    public Task DisposeAsync() => _database.DisposeAsync().AsTask();

    private async Task<int> IdJobAsync()
    {
        await using var context = _database.CreateContext();
        _idJob = await context.JobsAgendados.Select(job => job.IdJobAgendado).SingleAsync();
        return _idJob;
    }

    private async Task<List<JobExecucaoModel>> ListarAsync()
    {
        await using var context = _database.CreateContext();
        return await context.JobExecucoes.AsNoTracking().Include(item => item.Emails).ToListAsync();
    }

    private async Task<int> CriarExecucaoAsync(
        JobExecucaoStatus status,
        DateTime? iniciadoEm = null,
        DateTime? referencia = null)
    {
        var execucao = new JobExecucaoModel
        {
            IdJobAgendado = _idJob,
            DataReferencia = referencia ?? new DateTime(2026, 11, 23),
            IniciadoEm = iniciadoEm ?? PaperFlowTime.Now.AddMinutes(-5),
            Status = status,
            Resultado = "Execução iniciada."
        };

        await _database.SeedAsync(execucao);
        return execucao.IdJobExecucao;
    }

    private async Task<(Task<ServiceResult> Tarefa, InterceptadorAtualizacaoExecucao Interceptador)> IniciarComPortaAsync(
        Func<JobExecucaoService, Task<ServiceResult>> acao)
    {
        var interceptador = new InterceptadorAtualizacaoExecucao();
        var servico = new JobExecucaoService(new FabricaComInterceptador(_database.Options, interceptador), _clock);
        var tarefa = acao(servico);
        await interceptador.Alcancado.WaitAsync(LimiteEspera);
        return (tarefa, interceptador);
    }

    [Fact]
    public async Task ConcluirAsync_E_FalharAsync_Concorrentes_TerminalNaoSobrescrito()
    {
        var idExecucao = await CriarExecucaoAsync(JobExecucaoStatus.Executando);
        var (conclusao, porta) = await IniciarComPortaAsync(servico => servico.ConcluirAsync(
            idExecucao,
            new JobExecucaoConclusao { Resultado = "Conclusão concorrente." }));

        var falha = await _servico.FalharAsync(
            idExecucao,
            new JobExecucaoResultado(JobExecucaoResultadoCategoria.ValidacaoNegocio, "Falha concorrente."));
        porta.Liberar();
        var resultadoConclusao = await conclusao;

        Assert.True(falha.Success);
        Assert.False(resultadoConclusao.Success);
        Assert.Equal("Execução já encerrada; conclusão ignorada.", resultadoConclusao.Message);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Falhou, execucao.Status);
        Assert.Equal("Falha concorrente.", execucao.Resultado);
    }

    [Fact]
    public async Task ConcluirAsync_E_CancelarAsync_Concorrentes_TerminalNaoSobrescrito()
    {
        var idExecucao = await CriarExecucaoAsync(JobExecucaoStatus.Executando);
        var (conclusao, porta) = await IniciarComPortaAsync(servico => servico.ConcluirAsync(
            idExecucao,
            new JobExecucaoConclusao { Resultado = "Conclusão concorrente." }));

        var cancelamento = await _servico.CancelarAsync(idExecucao);
        porta.Liberar();
        var resultadoConclusao = await conclusao;

        Assert.True(cancelamento.Success);
        Assert.False(resultadoConclusao.Success);
        Assert.Equal("Execução já encerrada; conclusão ignorada.", resultadoConclusao.Message);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Cancelado, execucao.Status);
        Assert.Equal("Execução cancelada.", execucao.Resultado);
    }

    [Fact]
    public async Task FalharAsync_E_CancelarAsync_Concorrentes_TerminalNaoSobrescrito()
    {
        var idExecucao = await CriarExecucaoAsync(JobExecucaoStatus.Executando);
        var (falha, porta) = await IniciarComPortaAsync(servico => servico.FalharAsync(
            idExecucao,
            new JobExecucaoResultado(JobExecucaoResultadoCategoria.Email, "Falha concorrente.")));

        var cancelamento = await _servico.CancelarAsync(idExecucao);
        porta.Liberar();
        var resultadoFalha = await falha;

        Assert.True(cancelamento.Success);
        Assert.False(resultadoFalha.Success);
        Assert.Equal("Execução já encerrada; falha ignorada.", resultadoFalha.Message);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Cancelado, execucao.Status);
        Assert.Equal("Execução cancelada.", execucao.Resultado);
    }

    [Fact]
    public async Task DuasChamadasDeCancelarAsync_Concorrentes_DevemSerIdempotentes()
    {
        var idExecucao = await CriarExecucaoAsync(JobExecucaoStatus.Executando);
        var (primeira, porta) = await IniciarComPortaAsync(servico => servico.CancelarAsync(idExecucao));

        var segunda = await _servico.CancelarAsync(idExecucao);
        porta.Liberar();
        var resultadoPrimeira = await primeira;

        Assert.True(resultadoPrimeira.Success);
        Assert.True(segunda.Success);
        Assert.Equal("Execução cancelada.", resultadoPrimeira.Message);
        Assert.Equal("Execução cancelada.", segunda.Message);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Cancelado, execucao.Status);
        Assert.Equal("Execução cancelada.", execucao.Resultado);
    }

    [Fact]
    public async Task CancelarAsync_E_Recuperacao_Concorrentes_NaoDevemReabrirTerminal()
    {
        var idExecucao = await CriarExecucaoAsync(
            JobExecucaoStatus.Executando,
            _clock.Now.AddHours(-2));
        var (cancelamento, porta) = await IniciarComPortaAsync(servico => servico.CancelarAsync(idExecucao));

        await _servico.RecuperarExecucoesInterrompidasAsync();
        porta.Liberar();
        var resultadoCancelamento = await cancelamento;

        Assert.False(resultadoCancelamento.Success);
        Assert.Equal("Execução já encerrada; cancelamento ignorado.", resultadoCancelamento.Message);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Falhou, execucao.Status);
        Assert.Equal("Execução interrompida pela aplicação.", execucao.ErroDetalhes);
        Assert.Equal("A execução falhou.", execucao.Resultado);
    }

    [Fact]
    public async Task RegistrarEmailAsync_E_CancelarAsync_Concorrentes_UmaTransicaoValidaPrevalece()
    {
        var idExecucao = await CriarExecucaoAsync(JobExecucaoStatus.Executando);
        var registro = _servico.RegistrarEmailAsync(
            idExecucao,
            "destino@example.com",
            "Relatório",
            JobEmailStatus.Falhou,
            "segredo SMTP");
        var cancelamento = _servico.CancelarAsync(idExecucao);

        var resultados = await Task.WhenAll(registro, cancelamento);
        var resultadoRegistro = resultados[0];
        var resultadoCancelamento = resultados[1];

        Assert.Equal(1, resultados.Count(resultado => resultado.Success));
        var execucao = Assert.Single(await ListarAsync());
        Assert.Contains(execucao.Status, new[] { JobExecucaoStatus.Cancelado, JobExecucaoStatus.Falhou });

        if (execucao.Status == JobExecucaoStatus.Falhou)
        {
            Assert.True(resultadoRegistro.Success);
            Assert.False(resultadoCancelamento.Success);
            Assert.Equal("Falha de envio registrada no histórico.", resultadoRegistro.Message);
            var email = Assert.Single(execucao.Emails);
            Assert.Equal("destino@example.com", email.Destinatario);
            Assert.Equal(JobEmailStatus.Falhou, email.Status);
        }
        else
        {
            Assert.True(resultadoCancelamento.Success);
            Assert.False(resultadoRegistro.Success);
            Assert.Equal("Execução já encerrada; registro de e-mail ignorado.", resultadoRegistro.Message);
            Assert.Empty(execucao.Emails);
        }
    }

    [Fact]
    public async Task DuasChamadasDeRegistrarEmailAsync_Concorrentes_UmaTransicaoValidaPrevalece()
    {
        var idExecucao = await CriarExecucaoAsync(JobExecucaoStatus.Executando);
        var primeiro = _servico.RegistrarEmailAsync(
            idExecucao,
            "primeiro@example.com",
            "Relatório",
            JobEmailStatus.Falhou,
            "segredo SMTP 1");
        var segundo = _servico.RegistrarEmailAsync(
            idExecucao,
            "segundo@example.com",
            "Relatório",
            JobEmailStatus.Falhou,
            "segredo SMTP 2");

        var resultados = await Task.WhenAll(primeiro, segundo);

        Assert.Equal(1, resultados.Count(resultado => resultado.Success));
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Falhou, execucao.Status);
        Assert.Equal("Não foi possível enviar o e-mail.", execucao.Resultado);
        var email = Assert.Single(execucao.Emails);
        Assert.Contains(email.Destinatario, new[] { "primeiro@example.com", "segundo@example.com" });
        Assert.Equal(JobEmailStatus.Falhou, email.Status);
        Assert.Equal("Não foi possível enviar o e-mail.", email.Erro);
    }
}
