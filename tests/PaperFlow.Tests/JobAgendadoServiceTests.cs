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
    public async Task SalvarAsync_AlteracaoMesmoNome_DevePermitir()
    {
        await _service.SalvarAsync(NovoJob("Relatório diário"), inclusao: true);
        var job = Assert.Single(await ListarJobsAsync());
        var alteracao = NovoJob("RELATÓRIO DIÁRIO");
        alteracao.IdJobAgendado = job.IdJobAgendado;
        alteracao.Email = "outro@example.com";

        var resultado = await _service.SalvarAsync(alteracao, inclusao: false);

        Assert.True(resultado.Success);
        Assert.Equal("Job agendado alterado com sucesso.", resultado.Message);
        var alterado = Assert.Single(await ListarJobsAsync());
        Assert.Equal(job.IdJobAgendado, alterado.IdJobAgendado);
        Assert.Equal("RELATÓRIO DIÁRIO", alterado.Nome);
        Assert.Equal("outro@example.com", alterado.Email);
    }

    [Fact]
    public async Task SalvarAsync_AlteracaoParaNomeExistente_DeveRetornarErro()
    {
        await _service.SalvarAsync(NovoJob("Relatório A"), inclusao: true);
        await _service.SalvarAsync(NovoJob("Relatório B"), inclusao: true);
        var jobs = await ListarJobsAsync();
        var origem = jobs.Single(item => item.Nome == "Relatório A");
        var destino = jobs.Single(item => item.Nome == "Relatório B");
        var alteracao = NovoJob(destino.Nome);
        alteracao.IdJobAgendado = origem.IdJobAgendado;

        var resultado = await _service.SalvarAsync(alteracao, inclusao: false);

        Assert.False(resultado.Success);
        Assert.Equal(new[] { "Já existe um job com este nome." }, resultado.Errors["Nome"]);
        Assert.Equal(2, (await ListarJobsAsync()).Count);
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
    public async Task SalvarAsync_FrequenciaSemanal_DevePersistirDiasEHorario()
    {
        var job = NovoJob("Movimentação semanal");
        job.Frequencia = JobAgendadoFrequencia.Semanal;
        job.HoraDiaria = new TimeSpan(8, 0, 0);
        job.DiasSemana = "12345";
        job.IntervaloMinutos = 99;

        var resultado = await _service.SalvarAsync(job, inclusao: true);

        Assert.True(resultado.Success);
        var persistido = Assert.Single(await ListarJobsAsync());
        Assert.Equal(JobAgendadoFrequencia.Semanal, persistido.Frequencia);
        Assert.Equal("12345", persistido.DiasSemana);
        Assert.Equal(new TimeSpan(8, 0, 0), persistido.HoraDiaria);
        Assert.Null(persistido.IntervaloMinutos);
        Assert.Equal("Semanal (Seg, Ter, Qua, Qui, Sex) às 08:00", persistido.DescricaoFrequencia);
    }

    [Fact]
    public async Task SalvarAsync_FrequenciaSemanalSemDias_DeveRetornarErro()
    {
        var job = NovoJob("Semanal sem dias");
        job.Frequencia = JobAgendadoFrequencia.Semanal;
        job.DiasSemana = string.Empty;

        var resultado = await _service.SalvarAsync(job, inclusao: true);

        Assert.False(resultado.Success);
        Assert.Equal(
            new[] { "Selecione ao menos um dia da semana." },
            resultado.Errors[nameof(JobAgendadoModel.DiasSemana)]);
        Assert.Empty(await ListarJobsAsync());
        Assert.Empty(_scheduler.Sincronizados);
    }

    [Fact]
    public async Task SalvarAsync_AlteracaoSemanal_DevePreservarDiasNasRevalidacoes()
    {
        var job = NovoJob("Semanal");
        job.Frequencia = JobAgendadoFrequencia.Semanal;
        job.DiasSemana = "12345";
        await _service.SalvarAsync(job, inclusao: true);
        var persistido = Assert.Single(await ListarJobsAsync());

        var alteracao = NovoJob("Semanal");
        alteracao.IdJobAgendado = persistido.IdJobAgendado;
        alteracao.Frequencia = JobAgendadoFrequencia.Semanal;
        alteracao.HoraDiaria = new TimeSpan(8, 0, 0);
        alteracao.DiasSemana = "135";

        var resultadoEdicao = await _service.SalvarAsync(alteracao, inclusao: false);
        Assert.True(resultadoEdicao.Success);
        Assert.Equal("135", Assert.Single(await ListarJobsAsync()).DiasSemana);

        await _service.AlternarAtivoAsync(persistido.IdJobAgendado, ativo: false);
        await _service.AlternarAtivoAsync(persistido.IdJobAgendado, ativo: true);

        Assert.Equal("135", Assert.Single(await ListarJobsAsync()).DiasSemana);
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
    public async Task ListarAsync_ComExecucaoEmAndamento_DeveIndicarEmExecucaoAteConcluir()
    {
        await _service.SalvarAsync(NovoJob(), inclusao: true);
        var job = Assert.Single(await ListarJobsAsync());
        Assert.Equal("Agendado", Assert.Single(await _service.ListarAsync()).Estado);

        await _database.SeedAsync(new JobExecucaoModel
        {
            IdJobAgendado = job.IdJobAgendado,
            DataReferencia = new DateTime(2026, 11, 23, 8, 0, 0),
            IniciadoEm = new DateTime(2026, 11, 23, 8, 0, 0),
            Status = JobExecucaoStatus.Executando
        });

        Assert.Equal("Em execução", Assert.Single(await _service.ListarAsync()).Estado);
        Assert.Equal("Em execução", (await _service.ObterEstadosAsync())[job.IdJobAgendado]);

        await using (var context = _database.CreateContext())
        {
            var execucao = Assert.Single(context.JobExecucoes.ToList());
            execucao.Status = JobExecucaoStatus.Concluido;
            await context.SaveChangesAsync();
        }

        Assert.Equal("Agendado", (await _service.ObterEstadosAsync())[job.IdJobAgendado]);
    }

    [Fact]
    public async Task ListarAsync_JobInativoEmExecucao_DeveManterEstadoInativo()
    {
        await _service.SalvarAsync(NovoJob(), inclusao: true);
        var job = Assert.Single(await ListarJobsAsync());
        await _service.AlternarAtivoAsync(job.IdJobAgendado, ativo: false);
        await _database.SeedAsync(new JobExecucaoModel
        {
            IdJobAgendado = job.IdJobAgendado,
            DataReferencia = new DateTime(2026, 11, 23, 8, 0, 0),
            IniciadoEm = new DateTime(2026, 11, 23, 8, 0, 0),
            Status = JobExecucaoStatus.Executando
        });

        Assert.Equal("Inativo", (await _service.ObterEstadosAsync())[job.IdJobAgendado]);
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
            Task.FromResult<IReadOnlyDictionary<int, JobAgendamentoInfo>>(ids.ToDictionary(
                id => id,
                id => new JobAgendamentoInfo { IdJobAgendado = id, Estado = "Agendado", PossuiTrigger = true }));
    }
}
