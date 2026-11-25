using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;

namespace PaperFlow.Tests;

public class JobExecucaoTransicoesConcorrentesTests : IAsyncLifetime
{
    private static readonly TimeSpan LimiteEspera = TimeSpan.FromSeconds(10);

    private SqliteTestDatabase _database = null!;
    private JobExecucaoService _servico = null!;
    private int _idJob;

    public async Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _servico = new JobExecucaoService(_database.Factory);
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
        var servico = new JobExecucaoService(new FabricaComInterceptador(_database.Options, interceptador));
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
            PaperFlowTime.Now.AddHours(-2));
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
    public async Task RegistrarEmailAsync_E_CancelarAsync_Concorrentes_NaoDevemSobrescreverCancelado()
    {
        var idExecucao = await CriarExecucaoAsync(JobExecucaoStatus.Executando);
        var (registro, porta) = await IniciarComPortaAsync(servico => servico.RegistrarEmailAsync(
            idExecucao,
            "destino@example.com",
            "Relatório",
            JobEmailStatus.Falhou,
            "segredo SMTP"));

        var cancelamento = await _servico.CancelarAsync(idExecucao);
        porta.Liberar();
        var resultadoRegistro = await registro;

        Assert.True(cancelamento.Success);
        Assert.False(resultadoRegistro.Success);
        Assert.Equal("Execução já encerrada; registro de e-mail ignorado.", resultadoRegistro.Message);
        var execucao = Assert.Single(await ListarAsync());
        Assert.Equal(JobExecucaoStatus.Cancelado, execucao.Status);
        Assert.Equal("Execução cancelada.", execucao.Resultado);
        Assert.Empty(execucao.Emails);
    }
}
