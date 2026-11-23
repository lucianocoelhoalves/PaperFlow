using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class JobAgendadoServiceTests : IAsyncLifetime
{
    private SqliteTestDatabase _database = null!;
    private SchedulerFalso _scheduler = null!;
    private JobAgendadoService _service = null!;

    public Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _scheduler = new SchedulerFalso();
        _service = new JobAgendadoService(_database.Factory, new JobAgendadoValidator(), _scheduler);
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _database.DisposeAsync().AsTask();

    private static JobAgendadoModel NovoJob(string nome = "Movimentação diária") => new()
    {
        Nome = nome,
        Email = "londripaper@example.com",
        Frequencia = JobAgendadoFrequencia.Diaria,
        HoraDiaria = new TimeSpan(8, 30, 45),
        Ativo = true,
        EnviarSemMovimentacao = true
    };

    private async Task<List<JobAgendadoModel>> ListarJobsAsync()
    {
        await using var context = _database.CreateContext();
        return await context.JobsAgendados.AsNoTracking().ToListAsync();
    }

    [Fact]
    public async Task SalvarAsync_InclusaoValida_DeveSalvarNormalizadoESincronizar()
    {
        var resultado = await _service.SalvarAsync(NovoJob("  Relatório diário  "), inclusao: true);

        Assert.True(resultado.Success);
        Assert.Equal("Job agendado criado com sucesso.", resultado.Message);
        Assert.Empty(resultado.Errors);

        var job = Assert.Single(await ListarJobsAsync());
        Assert.Equal("Relatório diário", job.Nome);
        Assert.Equal("londripaper@example.com", job.Email);
        Assert.Equal(new TimeSpan(8, 30, 0), job.HoraDiaria);
        Assert.NotNull(job.DataCriacao);
        Assert.Single(_scheduler.Sincronizados);
    }

    [Fact]
    public async Task SalvarAsync_NomeDuplicado_DeveRetornarErro()
    {
        await _service.SalvarAsync(NovoJob("Relatório diário"), inclusao: true);

        var resultado = await _service.SalvarAsync(NovoJob("relatório diário"), inclusao: true);

        Assert.False(resultado.Success);
        Assert.Equal(new[] { "Já existe um job com este nome." }, resultado.Errors["Nome"]);
        Assert.Single(await ListarJobsAsync());
    }

    [Fact]
    public async Task SalvarAsync_IntervaloForaDaFaixa_DeveRetornarErro()
    {
        var job = NovoJob();
        job.Frequencia = JobAgendadoFrequencia.Intervalo;
        job.IntervaloMinutos = 4;

        var resultado = await _service.SalvarAsync(job, inclusao: true);

        Assert.False(resultado.Success);
        Assert.Equal(
            new[] { "Informe um intervalo entre 5 e 1440 minutos." },
            resultado.Errors[nameof(JobAgendadoModel.IntervaloMinutos)]);
        Assert.Empty(await ListarJobsAsync());
        Assert.Empty(_scheduler.Sincronizados);
    }

    [Fact]
    public async Task AlternarAtivoAsync_DeveAtualizarStatusESincronizar()
    {
        await _service.SalvarAsync(NovoJob(), inclusao: true);
        var job = Assert.Single(await ListarJobsAsync());

        var resultado = await _service.AlternarAtivoAsync(job.IdJobAgendado, ativo: false);

        Assert.True(resultado.Success);
        Assert.Equal("Job desativado com sucesso.", resultado.Message);
        Assert.False(Assert.Single(await ListarJobsAsync()).Ativo);
        Assert.Equal(2, _scheduler.Sincronizados.Count);
    }

    [Fact]
    public async Task ExcluirAsync_ComHistorico_DeveNegarExclusao()
    {
        await _service.SalvarAsync(NovoJob(), inclusao: true);
        var job = Assert.Single(await ListarJobsAsync());
        await _database.SeedAsync(new JobExecucaoModel
        {
            IdJobAgendado = job.IdJobAgendado,
            DataReferencia = new DateTime(2026, 11, 23),
            IniciadoEm = new DateTime(2026, 11, 23, 8, 0, 0),
            Status = JobExecucaoStatus.Concluido
        });

        var resultado = await _service.ExcluirAsync(job.IdJobAgendado);

        Assert.False(resultado.Success);
        Assert.Equal("Não é possível excluir o job: existe histórico de execuções vinculado.", resultado.Message);
        Assert.Empty(_scheduler.Removidos);
    }

    private sealed class SchedulerFalso : IJobSchedulerService
    {
        public List<JobAgendadoModel> Sincronizados { get; } = new();
        public List<int> Removidos { get; } = new();

        public Task SincronizarTodosAsync() => Task.CompletedTask;

        public Task SincronizarAsync(JobAgendadoModel job)
        {
            Sincronizados.Add(job);
            return Task.CompletedTask;
        }

        public Task RemoverAsync(int idJobAgendado)
        {
            Removidos.Add(idJobAgendado);
            return Task.CompletedTask;
        }

        public Task DispararAgoraAsync(int idJobAgendado) => Task.CompletedTask;

        public Task<IReadOnlyDictionary<int, JobAgendamentoInfo>> ObterAgendamentosAsync(IReadOnlyList<int> ids) =>
            Task.FromResult<IReadOnlyDictionary<int, JobAgendamentoInfo>>(new Dictionary<int, JobAgendamentoInfo>());
    }
}
