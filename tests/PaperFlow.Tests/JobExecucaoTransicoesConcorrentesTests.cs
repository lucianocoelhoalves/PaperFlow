using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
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

    private static async Task AguardarAsync(Task tarefa, string operacao)
    {
        try
        {
            await tarefa.WaitAsync(LimiteEspera);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"Tempo limite excedido ao aguardar {operacao}.", ex);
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
            throw new TimeoutException($"Tempo limite excedido ao aguardar {operacao}.", ex);
        }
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
            IniciadoEm = iniciadoEm ?? _clock.Now.AddMinutes(-5),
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
        await AguardarAsync(interceptador.Alcancado, "a barreira de atualização de execução");
        return (tarefa, interceptador);
    }

    [Fact]
    public async Task ConcluirAsync_E_FalharAsync_Concorrentes_TerminalNaoSobrescrito()
    {
        var idExecucao = await CriarExecucaoAsync(JobExecucaoStatus.Executando);
        var (conclusao, porta) = await IniciarComPortaAsync(servico => servico.ConcluirAsync(
            idExecucao,
            new JobExecucaoConclusao { Resultado = "Conclusão concorrente." }));

        var falha = await AguardarAsync(
            _servico.FalharAsync(
                idExecucao,
                new JobExecucaoResultado(JobExecucaoResultadoCategoria.ValidacaoNegocio, "Falha concorrente.")),
            "FalharAsync (operação concorrente)");
        porta.Liberar();
        var resultadoConclusao = await AguardarAsync(conclusao, "ConcluirAsync (operação com barreira)");

        Assert.True(falha.Success);
        Assert.False(resultadoConclusao.Success);
        Assert.Equal("Execução já encerrada; conclusão ignorada.", resultadoConclusao.Message);
        var execucao = Assert.Single(await AguardarAsync(ListarAsync(), "listagem de execuções"));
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

        var cancelamento = await AguardarAsync(
            _servico.CancelarAsync(idExecucao),
            "CancelarAsync (operação concorrente)");
        porta.Liberar();
        var resultadoConclusao = await AguardarAsync(conclusao, "ConcluirAsync (operação com barreira)");

        Assert.True(cancelamento.Success);
        Assert.False(resultadoConclusao.Success);
        Assert.Equal("Execução já encerrada; conclusão ignorada.", resultadoConclusao.Message);
        var execucao = Assert.Single(await AguardarAsync(ListarAsync(), "listagem de execuções"));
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

        var cancelamento = await AguardarAsync(
            _servico.CancelarAsync(idExecucao),
            "CancelarAsync (operação concorrente)");
        porta.Liberar();
        var resultadoFalha = await AguardarAsync(falha, "FalharAsync (operação com barreira)");

        Assert.True(cancelamento.Success);
        Assert.False(resultadoFalha.Success);
        Assert.Equal("Execução já encerrada; falha ignorada.", resultadoFalha.Message);
        var execucao = Assert.Single(await AguardarAsync(ListarAsync(), "listagem de execuções"));
        Assert.Equal(JobExecucaoStatus.Cancelado, execucao.Status);
        Assert.Equal("Execução cancelada.", execucao.Resultado);
    }

    [Fact]
    public async Task DuasChamadasDeCancelarAsync_Concorrentes_DevemSerIdempotentes()
    {
        var idExecucao = await CriarExecucaoAsync(JobExecucaoStatus.Executando);
        var (primeira, porta) = await IniciarComPortaAsync(servico => servico.CancelarAsync(idExecucao));

        var segunda = await AguardarAsync(
            _servico.CancelarAsync(idExecucao),
            "segunda chamada de CancelarAsync");
        porta.Liberar();
        var resultadoPrimeira = await AguardarAsync(primeira, "primeira chamada de CancelarAsync");

        Assert.True(resultadoPrimeira.Success);
        Assert.True(segunda.Success);
        Assert.Equal("Execução cancelada.", resultadoPrimeira.Message);
        Assert.Equal("Execução cancelada.", segunda.Message);
        var execucao = Assert.Single(await AguardarAsync(ListarAsync(), "listagem de execuções"));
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

        await AguardarAsync(
            _servico.RecuperarExecucoesInterrompidasAsync(),
            "RecuperarExecucoesInterrompidasAsync (operação concorrente)");
        porta.Liberar();
        var resultadoCancelamento = await AguardarAsync(cancelamento, "CancelarAsync (operação com barreira)");

        Assert.False(resultadoCancelamento.Success);
        Assert.Equal("Execução já encerrada; cancelamento ignorado.", resultadoCancelamento.Message);
        var execucao = Assert.Single(await AguardarAsync(ListarAsync(), "listagem de execuções"));
        Assert.Equal(JobExecucaoStatus.Falhou, execucao.Status);
        Assert.Equal("Execução interrompida pela aplicação.", execucao.ErroDetalhes);
        Assert.Equal("A execução falhou.", execucao.Resultado);
    }

    [Fact]
    public async Task RegistrarEmailAsync_E_CancelarAsync_Concorrentes_UmaTransicaoValidaPrevalece()
    {
        var idExecucao = await CriarExecucaoAsync(JobExecucaoStatus.Executando);
        var (cancelamento, porta) = await IniciarComPortaAsync(servico => servico.CancelarAsync(idExecucao));

        var tarefaRegistro = _servico.RegistrarEmailAsync(
            idExecucao,
            "destino@example.com",
            "Relatório",
            JobEmailStatus.Falhou,
            "segredo SMTP");
        var registro = await AguardarAsync(
            tarefaRegistro,
            "RegistrarEmailAsync (operação concorrente)");
        Assert.False(cancelamento.IsCompleted);
        porta.Liberar();

        var resultados = await AguardarAsync(
            Task.WhenAll(cancelamento, tarefaRegistro),
            "conclusão de CancelarAsync e RegistrarEmailAsync concorrentes");
        var resultadoCancelamento = resultados[0];
        var resultadoRegistro = resultados[1];

        Assert.Equal(1, resultados.Count(resultado => resultado.Success));
        Assert.True(resultadoRegistro.Success);
        Assert.Equal("Falha de envio registrada no histórico.", resultadoRegistro.Message);
        Assert.False(resultadoCancelamento.Success);
        Assert.Equal("Execução já encerrada; cancelamento ignorado.", resultadoCancelamento.Message);

        var execucao = Assert.Single(await AguardarAsync(ListarAsync(), "listagem de execuções"));
        Assert.Equal(JobExecucaoStatus.Falhou, execucao.Status);
        Assert.Equal("Não foi possível enviar o e-mail.", execucao.Resultado);
        var email = Assert.Single(execucao.Emails);
        Assert.Equal("destino@example.com", email.Destinatario);
        Assert.Equal(JobEmailStatus.Falhou, email.Status);
    }

    [Fact]
    public async Task DuasChamadasDeRegistrarEmailAsync_Concorrentes_UmaTransicaoValidaPrevalece()
    {
        var idExecucao = await CriarExecucaoAsync(JobExecucaoStatus.Executando);
        var barreira = new BarreiraInicioTransacao();
        var fabrica = new FabricaComInterceptador(_database.Options, barreira);
        var primeiroServico = new JobExecucaoService(fabrica, _clock);
        var segundoServico = new JobExecucaoService(fabrica, _clock);
        var primeiro = primeiroServico.RegistrarEmailAsync(
            idExecucao,
            "primeiro@example.com",
            "Relatório",
            JobEmailStatus.Falhou,
            "segredo SMTP 1");
        var segundo = segundoServico.RegistrarEmailAsync(
            idExecucao,
            "segundo@example.com",
            "Relatório",
            JobEmailStatus.Falhou,
            "segredo SMTP 2");

        await AguardarAsync(
            barreira.AmbasIniciadas,
            "início simultâneo das transações das duas chamadas de RegistrarEmailAsync");
        Assert.False(primeiro.IsCompleted);
        Assert.False(segundo.IsCompleted);

        barreira.LiberarPrimeira();
        var resultadoPrimeiro = await AguardarAsync(primeiro, "primeira chamada de RegistrarEmailAsync");
        barreira.LiberarSegunda();
        var resultadoSegundo = await AguardarAsync(segundo, "segunda chamada de RegistrarEmailAsync");

        Assert.True(resultadoPrimeiro.Success);
        Assert.Equal("Falha de envio registrada no histórico.", resultadoPrimeiro.Message);
        Assert.False(resultadoSegundo.Success);
        Assert.Equal("Execução já encerrada; registro de e-mail ignorado.", resultadoSegundo.Message);

        var execucao = Assert.Single(await AguardarAsync(ListarAsync(), "listagem de execuções"));
        Assert.Equal(JobExecucaoStatus.Falhou, execucao.Status);
        Assert.Equal("Não foi possível enviar o e-mail.", execucao.Resultado);
        var email = Assert.Single(execucao.Emails);
        Assert.Equal("primeiro@example.com", email.Destinatario);
        Assert.Equal(JobEmailStatus.Falhou, email.Status);
        Assert.Equal("Não foi possível enviar o e-mail.", email.Erro);
    }

    private sealed class BarreiraInicioTransacao : DbTransactionInterceptor
    {
        private readonly TaskCompletionSource _ambasIniciadas = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource[] _liberacoes =
        {
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        private int _ordem;

        public Task AmbasIniciadas => _ambasIniciadas.Task;

        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default)
        {
            var ordem = Interlocked.Increment(ref _ordem);
            if (ordem is 1 or 2)
            {
                if (ordem == 2)
                {
                    _ambasIniciadas.TrySetResult();
                }

                await _liberacoes[ordem - 1].Task.WaitAsync(cancellationToken);
            }

            return result;
        }

        public void LiberarPrimeira() => _liberacoes[0].TrySetResult();

        public void LiberarSegunda() => _liberacoes[1].TrySetResult();
    }
}
