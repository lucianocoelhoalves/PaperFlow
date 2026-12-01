using Microsoft.EntityFrameworkCore;
using Npgsql;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

[Trait("Category", "PostgreSQL")]
public class PostgresJobAgendadoIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan TempoLimite = TimeSpan.FromSeconds(10);

    private PostgresTestDatabase _database = null!;

    public async Task InitializeAsync() => _database = await PostgresTestDatabase.CreateAsync();

    public Task DisposeAsync() =>
        AguardarAsync(_database.DisposeAsync().AsTask(), "descarte do banco PostgreSQL de teste");

    [Fact]
    public async Task Migracao_DeveCriarIndiceUnicoCaseInsensitiveNoNome()
    {
        var definicao = await ConsultarTextoAsync(
            "SELECT indexdef FROM pg_indexes " +
            "WHERE tablename = 'JobAgendado' AND indexname = 'IX_JobAgendado_Nome'");

        Assert.Contains("lower(", definicao);
        Assert.Contains("\"Nome\"", definicao);
    }

    [Fact]
    public async Task IndiceUnico_DeveRejeitarNomeQueDiferenciaApenasPorCaixa()
    {
        await _database.SeedAsync(NovoJob("Relatório Diário"));

        var excecao = await AguardarAsync(
            Record.ExceptionAsync(async () => await _database.SeedAsync(NovoJob("relatório diário"))),
            "segunda inserção com variação de caixa");

        Assert.IsType<DbUpdateException>(excecao);
        Assert.Single(await ListarAsync());
    }

    [Fact]
    public async Task SalvarAsync_ComNomeQueDiferenciaApenasPorCaixa_DeveRetornarErroDeDuplicidade()
    {
        await _database.SeedAsync(NovoJob("Relatório Diário"));
        var serviço = new JobAgendadoService(
            _database.Factory,
            new JobAgendadoValidator(),
            new SchedulerSemOperacoes(),
            new ConsultaSemAgendamentos(),
            new JobSchedulerSerialization(),
            new TestAppClock(),
            new TestLogger<JobAgendadoService>());

        var resultado = await serviço.SalvarAsync(NovoJob("relatório diário"), inclusao: true);

        Assert.False(resultado.Success);
        Assert.Equal(new[] { "Já existe um job com este nome." }, resultado.Errors["Nome"]);
        Assert.Single(await ListarAsync());
    }

    private static JobAgendadoModel NovoJob(string nome) => new()
    {
        Nome = nome,
        Email = "londripaper@example.com",
        Frequencia = JobAgendadoFrequencia.Diaria,
        HoraDiaria = new TimeSpan(8, 0, 0),
        Ativo = true,
        EnviarSemMovimentacao = true
    };

    private async Task<List<JobAgendadoModel>> ListarAsync()
    {
        await using var contexto = _database.CreateContext();
        return await contexto.JobsAgendados.AsNoTracking().ToListAsync();
    }

    private async Task<string> ConsultarTextoAsync(string sql)
    {
        await using var conexao = new NpgsqlConnection(_database.ConnectionString);
        await AguardarAsync(conexao.OpenAsync(), "abertura da conexão PostgreSQL");
        await using var comando = new NpgsqlCommand(sql, conexao);
        var valor = await AguardarAsync(comando.ExecuteScalarAsync(), "consulta do índice no PostgreSQL");
        return Convert.ToString(valor)!;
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

    private sealed class SchedulerSemOperacoes : IJobSchedulerService, IJobSchedulerOperacoesInternas
    {
        public Task SincronizarTodosAsync() => Task.CompletedTask;

        public Task SincronizarAsync(JobAgendadoModel job) => Task.CompletedTask;

        public Task RemoverAsync(int idJobAgendado) => Task.CompletedTask;

        public Task DispararAgoraAsync(int idJobAgendado) => Task.CompletedTask;

        public Task<IReadOnlyDictionary<int, JobAgendamentoInfo>> ObterAgendamentosAsync(IReadOnlyList<int> ids) =>
            Task.FromResult<IReadOnlyDictionary<int, JobAgendamentoInfo>>(
                new Dictionary<int, JobAgendamentoInfo>());

        public Task<JobSchedulerDiagnostico> DiagnosticarAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new JobSchedulerDiagnostico());

        public Task<JobSchedulerReparo> RepararAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new JobSchedulerReparo());
    }

    private sealed class ConsultaSemAgendamentos : IJobSchedulerConsulta
    {
        public Task<IReadOnlyDictionary<int, JobAgendamentoInfo>> ObterAgendamentosAsync(IReadOnlyList<int> ids) =>
            Task.FromResult<IReadOnlyDictionary<int, JobAgendamentoInfo>>(
                new Dictionary<int, JobAgendamentoInfo>());
    }
}
