using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;

namespace PaperFlow.Tests;

public class PostgresJobExecucaoIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan TempoLimite = TimeSpan.FromSeconds(10);
    private const string IndiceExecutando =
        "IX_JobExecucao_IdJobAgendado_DataReferencia_Status_Executando";
    private const string IndiceConcluido =
        "IX_JobExecucao_IdJobAgendado_DataReferencia_Concluido";
    private const string IndiceTriggerTeste = "IX_Teste_JobExecucao_JobTrigger";
    private const string RestricaoTriggerTeste = "CK_Teste_JobTriggerNaoBloqueado";
    private const string MensagemDuplicidade = JobExecucaoResultado.MensagemDuplicidade;
    private const string MensagemPersistencia = "Não foi possível iniciar a execução do job.";

    private PostgresTestDatabase _database = null!;
    private JobExecucaoService _service = null!;

    public async Task InitializeAsync()
    {
        _database = await PostgresTestDatabase.CreateAsync();
        _service = new JobExecucaoService(_database.Factory, new TestAppClock());
    }

    public async Task DisposeAsync()
    {
        var nomeBanco = new NpgsqlConnectionStringBuilder(_database.ConnectionString).Database!;
        var conexaoAdmin = new NpgsqlConnectionStringBuilder(_database.ConnectionString)
        {
            Database = "postgres"
        };

        await AguardarAsync(_database.DisposeAsync().AsTask(), "descarte do banco PostgreSQL de teste");

        await using var conexao = new NpgsqlConnection(conexaoAdmin.ConnectionString);
        await AguardarAsync(conexao.OpenAsync(), "abertura da conexão de verificação do descarte");
        await using var comando = conexao.CreateCommand();
        comando.CommandText = "SELECT 1 FROM pg_database WHERE datname = @nome";
        comando.Parameters.AddWithValue("nome", nomeBanco);
        Assert.Null(await AguardarAsync(comando.ExecuteScalarAsync(), "verificação do descarte do banco"));
    }

    private static async Task<T> AguardarAsync<T>(Task<T> tarefa, string operacao)
    {
        try
        {
            return await tarefa.WaitAsync(TempoLimite);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"Tempo limite excedido ao aguardar {operacao}.", ex);
        }
    }

    private static async Task AguardarAsync(Task tarefa, string operacao)
    {
        try
        {
            await tarefa.WaitAsync(TempoLimite);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"Tempo limite excedido ao aguardar {operacao}.", ex);
        }
    }

    private static DateTime Referencia() => new(2026, 11, 26, 10, 30, 45, DateTimeKind.Unspecified);

    private static DateTime ReferenciaNormalizada() => new(2026, 11, 26, 10, 30, 0, DateTimeKind.Unspecified);

    private async Task<int> SeedJobAsync(string nome)
    {
        var job = new JobAgendadoModel
        {
            Nome = nome,
            Email = "job@teste.com",
            Ativo = true
        };

        await _database.SeedAsync(job);
        return job.IdJobAgendado;
    }

    private async Task<int> SeedExecucaoAsync(
        int idJobAgendado,
        DateTime referencia,
        JobExecucaoStatus status,
        string jobTrigger)
    {
        var execucao = new JobExecucaoModel
        {
            IdJobAgendado = idJobAgendado,
            DataReferencia = referencia,
            Status = status,
            IniciadoEm = new DateTime(2026, 11, 26, 9, 0, 0, DateTimeKind.Unspecified),
            Origem = JobAgendadoOrigem.Agendado,
            Resultado = "Execução iniciada.",
            JobTrigger = jobTrigger
        };

        await _database.SeedAsync(execucao);
        return execucao.IdJobExecucao;
    }

    private async Task<List<JobExecucaoModel>> ListarExecucoesAsync()
    {
        await using var context = _database.CreateContext();
        return await context.JobExecucoes
            .AsNoTracking()
            .OrderBy(execucao => execucao.IdJobExecucao)
            .ToListAsync();
    }

    private async Task<string> ObterDefinicaoIndiceAsync(string nome)
    {
        await using var conexao = new NpgsqlConnection(_database.ConnectionString);
        await AguardarAsync(conexao.OpenAsync(), "abertura da conexão de consulta de índice");
        await using var comando = conexao.CreateCommand();
        comando.CommandText =
            "SELECT indexdef FROM pg_indexes WHERE schemaname = current_schema() AND indexname = @nome";
        comando.Parameters.AddWithValue("nome", nome);
        return Assert.IsType<string>(
            await AguardarAsync(comando.ExecuteScalarAsync(), "consulta de definição de índice"));
    }

    private async Task<int> ContarSessoesAtivasAsync()
    {
        await using var conexao = new NpgsqlConnection(_database.ConnectionString);
        await AguardarAsync(conexao.OpenAsync(), "abertura da conexão de contagem de sessões");
        await using var comando = conexao.CreateCommand();
        comando.CommandText =
            """
            SELECT count(*)::int
            FROM pg_stat_activity
            WHERE datname = current_database()
              AND pid <> pg_backend_pid()
              AND COALESCE(state, '') <> 'idle'
            """;
        return Convert.ToInt32(await AguardarAsync(
            comando.ExecuteScalarAsync(),
            "contagem de sessões ativas"));
    }

    private JobExecucaoService CriarServicoComBarreira(string operacao, out BarreiraComandoExecucao barreira)
    {
        barreira = new BarreiraComandoExecucao(operacao, TempoLimite);
        return new JobExecucaoService(
            new FabricaComInterceptador(_database.Options, barreira),
            new TestAppClock());
    }

    [Fact]
    public async Task Migracao_DeveCriarIndicesUnicosParciaisDeDeduplicacao()
    {
        foreach (var indice in new[] { IndiceExecutando, IndiceConcluido })
        {
            var definicao = await ObterDefinicaoIndiceAsync(indice);
            Assert.Contains("UNIQUE", definicao, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("\"IdJobAgendado\"", definicao, StringComparison.Ordinal);
            Assert.Contains("\"DataReferencia\"", definicao, StringComparison.Ordinal);
        }

        var definicaoExecutando = await ObterDefinicaoIndiceAsync(IndiceExecutando);
        var definicaoConcluido = await ObterDefinicaoIndiceAsync(IndiceConcluido);

        Assert.Contains("\"Status\" = 1", definicaoExecutando, StringComparison.Ordinal);
        Assert.Contains("\"Status\" = 2", definicaoConcluido, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IniciarAsync_ConcorrenciaRealMesmaReferencia_DevePersistirSomenteUmaExecucao()
    {
        var idJob = await SeedJobAsync("job-concorrencia-mesma-referencia");
        var servico = CriarServicoComBarreira("SELECT", out var barreira);

        var tentativas = new[]
        {
            Task.Run(() => servico.IniciarAsync(idJob, Referencia(), JobAgendadoOrigem.Agendado, "trigger-a")),
            Task.Run(() => servico.IniciarAsync(idJob, Referencia(), JobAgendadoOrigem.Manual, "trigger-b"))
        };

        try
        {
            await AguardarAsync(barreira.Alcancado, "sobreposição das consultas de deduplicação");
        }
        finally
        {
            barreira.Liberar();
        }

        var resultados = await AguardarAsync(
            Task.WhenAll(tentativas),
            "duas chamadas concorrentes de IniciarAsync");
        var execucoes = await ListarExecucoesAsync();

        Assert.Equal(1, resultados.Count(resultado => resultado.Success));
        Assert.Equal(1, resultados.Count(resultado =>
            !resultado.Success && resultado.Message == MensagemDuplicidade));
        Assert.Null(resultados.Single(resultado => !resultado.Success).Value);
        Assert.Equal(2, barreira.Consultas);

        var execucao = Assert.Single(execucoes);
        Assert.Equal(JobExecucaoStatus.Executando, execucao.Status);
        Assert.Equal(ReferenciaNormalizada(), execucao.DataReferencia);
        Assert.Null(execucao.ErroDetalhes);
        Assert.Equal(0, await ContarSessoesAtivasAsync());
    }

    [Fact]
    public async Task IniciarAsync_ConcorrenciaRealReferenciasDiferentes_DeveAceitarAmbas()
    {
        var idJob = await SeedJobAsync("job-concorrencia-referencias-diferentes");
        var servico = CriarServicoComBarreira("SELECT", out var barreira);

        var tentativas = new[]
        {
            Task.Run(() => servico.IniciarAsync(idJob, Referencia(), JobAgendadoOrigem.Agendado, "trigger-a")),
            Task.Run(() => servico.IniciarAsync(idJob, Referencia().AddHours(1), JobAgendadoOrigem.Manual, "trigger-b"))
        };

        try
        {
            await AguardarAsync(barreira.Alcancado, "sobreposição das consultas de deduplicação");
        }
        finally
        {
            barreira.Liberar();
        }

        var resultados = await AguardarAsync(
            Task.WhenAll(tentativas),
            "duas chamadas concorrentes de IniciarAsync com referências diferentes");

        Assert.Equal(2, resultados.Count(resultado => resultado.Success));
        Assert.Equal(2, barreira.Consultas);

        var execucoes = await ListarExecucoesAsync();
        Assert.Equal(2, execucoes.Count);
        Assert.All(execucoes, execucao => Assert.Equal(JobExecucaoStatus.Executando, execucao.Status));
        Assert.Equal(
            new[] { ReferenciaNormalizada(), ReferenciaNormalizada().AddHours(1) },
            execucoes.Select(execucao => execucao.DataReferencia).OrderBy(referencia => referencia).ToArray());
        Assert.Equal(0, await ContarSessoesAtivasAsync());
    }

    [Fact]
    public async Task IniciarAsync_QuandoJaExisteExecutando_DeveNegarSemAlterarEstado()
    {
        var idJob = await SeedJobAsync("job-executando");
        await _service.IniciarAsync(idJob, Referencia(), JobAgendadoOrigem.Agendado, "trigger-inicial");

        var resultado = await _service.IniciarAsync(
            idJob,
            Referencia(),
            JobAgendadoOrigem.Manual,
            "trigger-repetido");

        Assert.False(resultado.Success);
        Assert.Equal(MensagemDuplicidade, resultado.Message);
        var execucao = Assert.Single(await ListarExecucoesAsync());
        Assert.Equal(JobExecucaoStatus.Executando, execucao.Status);
        Assert.Equal("trigger-inicial", execucao.JobTrigger);
        Assert.Null(execucao.ErroDetalhes);
    }

    [Fact]
    public async Task IniciarAsync_QuandoJaExisteConcluido_DeveNegarSemAlterarEstado()
    {
        var idJob = await SeedJobAsync("job-concluido");
        var inicio = await _service.IniciarAsync(idJob, Referencia(), JobAgendadoOrigem.Agendado, "trigger-inicial");
        var conclusao = await _service.ConcluirAsync(
            inicio.Value.IdJobExecucao,
            new JobExecucaoConclusao
            {
                QuantidadePedidos = 2,
                Pacotes = 3,
                ValorTotal = 10,
                EnviouEmail = true,
                Resultado = "Concluído no teste"
            });
        Assert.True(conclusao.Success);

        var resultado = await _service.IniciarAsync(
            idJob,
            Referencia(),
            JobAgendadoOrigem.Manual,
            "trigger-repetido");

        Assert.False(resultado.Success);
        Assert.Equal(MensagemDuplicidade, resultado.Message);
        var execucao = Assert.Single(await ListarExecucoesAsync());
        Assert.Equal(JobExecucaoStatus.Concluido, execucao.Status);
        Assert.Equal("Concluído no teste", execucao.Resultado);
        Assert.NotNull(execucao.FinalizadoEm);
        Assert.Null(execucao.ErroDetalhes);
    }

    [Fact]
    public async Task IniciarAsync_AposFalhou_DevePermitirNovaExecucaoParaMesmaReferencia()
    {
        var idJob = await SeedJobAsync("job-falhou");
        var inicio = await _service.IniciarAsync(idJob, Referencia(), JobAgendadoOrigem.Agendado, "trigger-falho");
        var falha = await _service.FalharAsync(
            inicio.Value.IdJobExecucao,
            new JobExecucaoResultado(JobExecucaoResultadoCategoria.Infraestrutura, "Falha no teste"));
        Assert.True(falha.Success);

        var resultado = await _service.IniciarAsync(
            idJob,
            Referencia(),
            JobAgendadoOrigem.Manual,
            "trigger-nova");

        Assert.True(resultado.Success);
        Assert.Equal(JobExecucaoStatus.Executando, resultado.Value.Status);
        var execucoes = await ListarExecucoesAsync();
        Assert.Equal(2, execucoes.Count);
        Assert.Equal(
            new[] { JobExecucaoStatus.Falhou, JobExecucaoStatus.Executando },
            execucoes.Select(execucao => execucao.Status).ToArray());
    }

    [Fact]
    public async Task IniciarAsync_AposCancelado_DevePermitirNovaExecucaoParaMesmaReferencia()
    {
        var idJob = await SeedJobAsync("job-cancelado");
        var inicio = await _service.IniciarAsync(idJob, Referencia(), JobAgendadoOrigem.Agendado, "trigger-cancelado");
        var cancelamento = await _service.CancelarAsync(inicio.Value.IdJobExecucao);
        Assert.True(cancelamento.Success);

        var resultado = await _service.IniciarAsync(
            idJob,
            Referencia(),
            JobAgendadoOrigem.Manual,
            "trigger-nova");

        Assert.True(resultado.Success);
        Assert.Equal(JobExecucaoStatus.Executando, resultado.Value.Status);
        var execucoes = await ListarExecucoesAsync();
        Assert.Equal(2, execucoes.Count);
        Assert.Equal(
            new[] { JobExecucaoStatus.Cancelado, JobExecucaoStatus.Executando },
            execucoes.Select(execucao => execucao.Status).ToArray());
    }

    [Fact]
    public async Task FalharAsync_ConcorrenciaRealMesmaExecucao_DeveAplicarTransicaoUmaVez()
    {
        var idJob = await SeedJobAsync("job-transicoes-concorrentes");
        var inicio = await _service.IniciarAsync(idJob, Referencia(), JobAgendadoOrigem.Agendado, "trigger-transicao");
        var servico = CriarServicoComBarreira("UPDATE", out var barreira);
        var resultadoFalha = new JobExecucaoResultado(
            JobExecucaoResultadoCategoria.Infraestrutura,
            "Falha concorrente");

        var tentativas = new[]
        {
            Task.Run(() => servico.FalharAsync(inicio.Value.IdJobExecucao, resultadoFalha)),
            Task.Run(() => servico.FalharAsync(inicio.Value.IdJobExecucao, resultadoFalha))
        };

        try
        {
            await AguardarAsync(barreira.Alcancado, "sobreposição das atualizações de estado");
        }
        finally
        {
            barreira.Liberar();
        }

        var resultados = await AguardarAsync(
            Task.WhenAll(tentativas),
            "duas transições concorrentes de FalharAsync");

        Assert.Equal(1, resultados.Count(resultado => resultado.Success));
        Assert.Equal(1, resultados.Count(resultado =>
            !resultado.Success && resultado.Message == "Execução já encerrada; falha ignorada."));
        Assert.Equal(2, barreira.Consultas);

        var execucao = Assert.Single(await ListarExecucoesAsync());
        Assert.Equal(JobExecucaoStatus.Falhou, execucao.Status);
        Assert.Equal("Falha concorrente", execucao.Resultado);
        Assert.NotNull(execucao.FinalizadoEm);
        Assert.Equal(0, await ContarSessoesAtivasAsync());
    }

    [Fact]
    public async Task IniciarAsync_OutraViolacaoUnicaReal_NaoDeveSerClassificadaComoDuplicidade()
    {
        var idJob = await SeedJobAsync("job-outra-unica");
        await _database.ExecuteSqlAsync(
            $"CREATE UNIQUE INDEX \"{IndiceTriggerTeste}\" ON \"JobExecucao\" (\"JobTrigger\") WHERE \"JobTrigger\" IS NOT NULL");
        await SeedExecucaoAsync(
            idJob,
            Referencia().AddHours(-1),
            JobExecucaoStatus.Falhou,
            "trigger-conflito");

        var resultado = await _service.IniciarAsync(
            idJob,
            Referencia(),
            JobAgendadoOrigem.Agendado,
            "trigger-conflito");

        Assert.False(resultado.Success);
        Assert.Equal(MensagemPersistencia, resultado.Message);
        Assert.DoesNotContain(MensagemDuplicidade, resultado.Message);
        Assert.Single(await ListarExecucoesAsync());
    }

    [Fact]
    public async Task IniciarAsync_ViolacaoIntegridadeNaoUnicaReal_DeveClassificarPersistencia()
    {
        var idJob = await SeedJobAsync("job-integridade");
        await _database.ExecuteSqlAsync(
            $"ALTER TABLE \"JobExecucao\" ADD CONSTRAINT \"{RestricaoTriggerTeste}\" CHECK (\"JobTrigger\" IS DISTINCT FROM 'bloqueado')");

        var resultado = await _service.IniciarAsync(
            idJob,
            Referencia(),
            JobAgendadoOrigem.Agendado,
            "bloqueado");

        Assert.False(resultado.Success);
        Assert.Equal(MensagemPersistencia, resultado.Message);
        Assert.DoesNotContain(MensagemDuplicidade, resultado.Message);
        Assert.Empty(await ListarExecucoesAsync());
    }

    private sealed class BarreiraComandoExecucao : DbCommandInterceptor, IDisposable
    {
        private readonly string _operacao;
        private readonly TaskCompletionSource _alcancado = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _liberar = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationTokenSource _prazo;
        private int _consultas;

        public BarreiraComandoExecucao(string operacao, TimeSpan tempoLimite)
        {
            _operacao = operacao;
            _prazo = new CancellationTokenSource(tempoLimite);
        }

        public Task Alcancado => _alcancado.Task;

        public int Consultas => Volatile.Read(ref _consultas);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            await PausarAsync(command, cancellationToken);
            return result;
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            await PausarAsync(command, cancellationToken);
            return result;
        }

        public void Liberar() => _liberar.TrySetResult();

        public void Dispose() => _prazo.Dispose();

        private async ValueTask PausarAsync(DbCommand command, CancellationToken cancellationToken)
        {
            if (!EhComandoEsperado(command.CommandText))
            {
                return;
            }

            var ordem = Interlocked.Increment(ref _consultas);
            if (ordem > 2)
            {
                return;
            }

            if (ordem == 2)
            {
                _alcancado.TrySetResult();
            }

            using var ligacao = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _prazo.Token);
            try
            {
                await _liberar.Task.WaitAsync(ligacao.Token);
            }
            catch (OperationCanceledException ex) when (_prazo.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"Tempo limite excedido na barreira de {_operacao} em JobExecucao.",
                    ex);
            }
        }

        private bool EhComandoEsperado(string sql) =>
            sql.Contains(_operacao, StringComparison.OrdinalIgnoreCase)
            && sql.Contains("\"JobExecucao\"", StringComparison.Ordinal);
    }
}
