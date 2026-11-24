using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class JobAgendadoServiceTests : IAsyncLifetime
{
    private const string MensagemFalhaSincronizacao =
        "Os dados do job foram salvos, mas a sincronização do agendamento falhou. " +
        "O agendamento pode não estar ativo até a próxima inicialização.";

    private SqliteTestDatabase _database = null!;
    private SchedulerFalso _scheduler = null!;
    private TestLogger<JobAgendadoService> _logger = null!;
    private JobAgendadoService _service = null!;

    public Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _scheduler = new SchedulerFalso();
        _logger = new TestLogger<JobAgendadoService>();
        _service = CriarServico(_database.Factory);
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

    private JobAgendadoService CriarServico(IDbContextFactory<PaperFlowContext> factory) =>
        new(factory, new JobAgendadoValidator(), _scheduler, _logger);

    private async Task<List<JobAgendadoModel>> ListarJobsAsync()
    {
        await using var context = _database.CreateContext();
        return await context.JobsAgendados.AsNoTracking().ToListAsync();
    }

    private TestLogEntry ObterUnicoLogDeErro()
    {
        var erros = _logger.Entries
            .Where(entry => entry.Level == LogLevel.Error)
            .ToList();
        return Assert.Single(erros);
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
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Error);
    }

    [Fact]
    public async Task SalvarAsync_InclusaoComFalhaDoScheduler_DevePersistirERetornarFalha()
    {
        _scheduler.FalharSincronizacao = true;

        var resultado = await _service.SalvarAsync(NovoJob("  Relatório diário  "), inclusao: true);

        Assert.False(resultado.Success);
        Assert.Equal(MensagemFalhaSincronizacao, resultado.Message);
        Assert.Empty(resultado.Errors);

        var job = Assert.Single(await ListarJobsAsync());
        Assert.Equal("Relatório diário", job.Nome);
        Assert.Single(_scheduler.Sincronizados);
        Assert.Equal(job.IdJobAgendado, Assert.Single(_scheduler.Sincronizados).IdJobAgendado);

        var log = ObterUnicoLogDeErro();
        Assert.Equal("Criacao", log.Values["Operacao"]);
        Assert.Equal(job.IdJobAgendado, log.Values["IdJobAgendado"]);
        Assert.Equal(typeof(InvalidOperationException).FullName, log.Values["ExceptionType"]);
        Assert.Equal(string.Empty, log.Values["SqlState"]);
        Assert.Null(log.Exception);
        Assert.DoesNotContain("senha=123", log.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("senha=123", resultado.Message, StringComparison.Ordinal);

        var api = resultado.ToApiResult();
        Assert.False(api.Success);
        Assert.Equal(MensagemFalhaSincronizacao, api.Message);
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
    public async Task SalvarAsync_AlteracaoComFalhaDoScheduler_DevePersistirERetornarFalha()
    {
        await _service.SalvarAsync(NovoJob("Relatório diário"), inclusao: true);
        var original = Assert.Single(await ListarJobsAsync());
        var alteracao = NovoJob("Relatório diário");
        alteracao.IdJobAgendado = original.IdJobAgendado;
        alteracao.Email = "outro@example.com";
        _scheduler.FalharSincronizacao = true;

        var resultado = await _service.SalvarAsync(alteracao, inclusao: false);

        Assert.False(resultado.Success);
        Assert.Equal(MensagemFalhaSincronizacao, resultado.Message);

        var alterado = Assert.Single(await ListarJobsAsync());
        Assert.Equal(original.IdJobAgendado, alterado.IdJobAgendado);
        Assert.Equal("outro@example.com", alterado.Email);
        Assert.Equal(2, _scheduler.Sincronizados.Count);

        var log = ObterUnicoLogDeErro();
        Assert.Equal("Alteracao", log.Values["Operacao"]);
        Assert.Equal(original.IdJobAgendado, log.Values["IdJobAgendado"]);
        Assert.DoesNotContain("senha=123", log.Message, StringComparison.Ordinal);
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
    public async Task SalvarAsync_FalhaDePersistencia_NaoDeveTentarSincronizar()
    {
        var servico = CriarServico(new FabricaPersistenciaFalha(_database.Options));

        var resultado = await servico.SalvarAsync(NovoJob(), inclusao: true);

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível salvar o job agendado.", resultado.Message);
        Assert.Empty(await ListarJobsAsync());
        Assert.Empty(_scheduler.Sincronizados);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Error);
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
    public async Task AlternarAtivoAsync_AtivacaoBemSucedida_DevePersistirESincronizar()
    {
        await _service.SalvarAsync(NovoJob(), inclusao: true);
        var job = Assert.Single(await ListarJobsAsync());
        await _service.AlternarAtivoAsync(job.IdJobAgendado, ativo: false);

        var resultado = await _service.AlternarAtivoAsync(job.IdJobAgendado, ativo: true);

        Assert.True(resultado.Success);
        Assert.Equal("Job ativado com sucesso.", resultado.Message);
        Assert.True(Assert.Single(await ListarJobsAsync()).Ativo);
        Assert.Equal(3, _scheduler.Sincronizados.Count);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Error);
    }

    [Fact]
    public async Task AlternarAtivoAsync_AtivacaoComFalhaDoScheduler_DevePersistirERetornarFalha()
    {
        await _service.SalvarAsync(NovoJob(), inclusao: true);
        var job = Assert.Single(await ListarJobsAsync());
        await _service.AlternarAtivoAsync(job.IdJobAgendado, ativo: false);
        _scheduler.FalharSincronizacao = true;

        var resultado = await _service.AlternarAtivoAsync(job.IdJobAgendado, ativo: true);

        Assert.False(resultado.Success);
        Assert.Equal(MensagemFalhaSincronizacao, resultado.Message);
        Assert.True(Assert.Single(await ListarJobsAsync()).Ativo);
        Assert.Equal(3, _scheduler.Sincronizados.Count);

        var log = ObterUnicoLogDeErro();
        Assert.Equal("Ativacao", log.Values["Operacao"]);
        Assert.Equal(job.IdJobAgendado, log.Values["IdJobAgendado"]);
        Assert.DoesNotContain("senha=123", log.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AlternarAtivoAsync_DesativacaoComFalhaDoScheduler_DevePersistirERetornarFalha()
    {
        await _service.SalvarAsync(NovoJob(), inclusao: true);
        var job = Assert.Single(await ListarJobsAsync());
        _scheduler.FalharSincronizacao = true;

        var resultado = await _service.AlternarAtivoAsync(job.IdJobAgendado, ativo: false);

        Assert.False(resultado.Success);
        Assert.Equal(MensagemFalhaSincronizacao, resultado.Message);
        Assert.False(Assert.Single(await ListarJobsAsync()).Ativo);
        Assert.Equal(2, _scheduler.Sincronizados.Count);

        var log = ObterUnicoLogDeErro();
        Assert.Equal("Desativacao", log.Values["Operacao"]);
        Assert.Equal(job.IdJobAgendado, log.Values["IdJobAgendado"]);
        Assert.DoesNotContain("senha=123", log.Message, StringComparison.Ordinal);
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
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Error);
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
        public bool FalharSincronizacao { get; set; }
        public Exception Excecao { get; set; } = new InvalidOperationException("Falha interna senha=123");

        public Task SincronizarTodosAsync() => Task.CompletedTask;

        public Task SincronizarAsync(JobAgendadoModel job)
        {
            Sincronizados.Add(job);
            if (FalharSincronizacao)
            {
                throw Excecao;
            }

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

        public Task<JobSchedulerDiagnostico> DiagnosticarAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new JobSchedulerDiagnostico());

        public Task<JobSchedulerReparo> RepararAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new JobSchedulerReparo());
    }

    private sealed class FabricaPersistenciaFalha : IDbContextFactory<PaperFlowContext>
    {
        private readonly DbContextOptions<PaperFlowContext> _options;

        public FabricaPersistenciaFalha(DbContextOptions<PaperFlowContext> options) => _options = options;

        public PaperFlowContext CreateDbContext() => new ContextoPersistenciaFalha(_options);

        public Task<PaperFlowContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class ContextoPersistenciaFalha : PaperFlowContext
    {
        public ContextoPersistenciaFalha(DbContextOptions<PaperFlowContext> options) : base(options)
        {
        }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
            throw new DbUpdateException("Falha de persistência simulada.");
    }
}
