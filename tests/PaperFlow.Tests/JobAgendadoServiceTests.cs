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

    private static readonly TimeSpan TempoLimite = TimeSpan.FromSeconds(10);

    private SqliteTestDatabase _database = null!;
    private SchedulerFalso _scheduler = null!;
    private SchedulerConsultaFalso _consulta = null!;
    private JobSchedulerSerialization _serializacao = null!;
    private TestLogger<JobAgendadoService> _logger = null!;
    private readonly TestAppClock _clock = new();
    private JobAgendadoService _service = null!;

    public Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _scheduler = new SchedulerFalso();
        _consulta = new SchedulerConsultaFalso();
        _serializacao = new JobSchedulerSerialization();
        _logger = new TestLogger<JobAgendadoService>();
        _service = CriarServico(_database.Factory);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _database.DisposeAsync();
        _serializacao.Dispose();
    }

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
        new(factory, new JobAgendadoValidator(), _scheduler, _consulta, _serializacao, _clock, _logger);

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
    public async Task ListarAsync_DeveConsultarAgendamentosPelaInterfaceDeConsulta()
    {
        await _service.SalvarAsync(NovoJob(), inclusao: true);
        var job = Assert.Single(await ListarJobsAsync());

        var lista = await _service.ListarAsync();

        Assert.Equal("Agendado", Assert.Single(lista).Estado);
        Assert.Equal(new[] { job.IdJobAgendado }, _consulta.UltimosIds);
    }

    [Fact]
    public async Task ListarAsync_DeveExibirProximaExecucaoNoFusoConfigurado()
    {
        _consulta.ProximaExecucaoUtc = new DateTimeOffset(2026, 11, 25, 13, 0, 0, TimeSpan.Zero);
        await _service.SalvarAsync(NovoJob(), inclusao: true);

        var job = Assert.Single(await _service.ListarAsync());

        Assert.Equal(new DateTime(2026, 11, 25, 10, 0, 0), job.ProximaExecucao);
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

    [Fact]
    public async Task ExcluirAsync_DeveRemoverNoQuartzAntesDePersistirExclusao()
    {
        await _database.SeedAsync(NovoJob());
        var job = Assert.Single(await ListarJobsAsync());
        var ordem = new List<string>();
        _scheduler.AoRemover = () =>
        {
            ordem.Add("Quartz");
            return Task.CompletedTask;
        };
        var servico = new JobAgendadoService(
            new FabricaPersistenciaEspiao(_database.Options, () => ordem.Add("Banco")),
            new JobAgendadoValidator(),
            _scheduler,
            _consulta,
            _serializacao,
            _clock,
            new TestLogger<JobAgendadoService>());

        var resultado = await servico.ExcluirAsync(job.IdJobAgendado);

        Assert.True(resultado.Success);
        Assert.Equal(new[] { "Quartz", "Banco" }, ordem);
        Assert.Equal(new[] { job.IdJobAgendado }, _scheduler.Removidos);
        Assert.Empty(await ListarJobsAsync());
    }

    [Fact]
    public async Task ExcluirAsync_QuandoFalhaNoQuartz_NaoDevePersistirExclusao()
    {
        await _database.SeedAsync(NovoJob());
        var job = Assert.Single(await ListarJobsAsync());
        var persistencias = 0;
        var servico = new JobAgendadoService(
            new FabricaPersistenciaEspiao(_database.Options, () => persistencias++),
            new JobAgendadoValidator(),
            _scheduler,
            _consulta,
            _serializacao,
            _clock,
            new TestLogger<JobAgendadoService>());
        _scheduler.FalharRemocao = true;

        var resultado = await servico.ExcluirAsync(job.IdJobAgendado);

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível remover o agendamento do job.", resultado.Message);
        Assert.Equal(1, _scheduler.TentativasRemocao);
        Assert.Empty(_scheduler.Removidos);
        Assert.Equal(0, persistencias);
        Assert.Single(await ListarJobsAsync());
    }

    [Fact]
    public async Task ExcluirAsync_QuandoPersistenciaFalhaAposQuartz_DeveRetornarFalhaEManterDivergenciaRecuperavel()
    {
        await _database.SeedAsync(NovoJob());
        var job = Assert.Single(await ListarJobsAsync());
        var servico = new JobAgendadoService(
            new FabricaPersistenciaFalha(_database.Options),
            new JobAgendadoValidator(),
            _scheduler,
            _consulta,
            _serializacao,
            _clock,
            new TestLogger<JobAgendadoService>());

        var resultado = await servico.ExcluirAsync(job.IdJobAgendado);

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível excluir o job agendado.", resultado.Message);
        Assert.Equal(new[] { job.IdJobAgendado }, _scheduler.Removidos);
        Assert.Equal(1, _scheduler.TentativasRemocao);
        Assert.Single(await ListarJobsAsync());
    }

    [Fact]
    public async Task ExcluirAsync_QuandoEntreQuartzEBanco_DeveImpedirRepararAsync()
    {
        await _database.SeedAsync(NovoJob());
        var job = Assert.Single(await ListarJobsAsync());
        var quartzRemovido = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var liberarExclusao = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _scheduler.Serializacao = _serializacao;
        _scheduler.AoRemover = async () =>
        {
            quartzRemovido.TrySetResult();
            await liberarExclusao.Task.WaitAsync(TempoLimite);
        };

        Task<ServiceResult>? exclusao = null;
        Task<JobSchedulerReparo>? reparo = null;

        try
        {
            exclusao = Task.Run(() => _service.ExcluirAsync(job.IdJobAgendado));
            await quartzRemovido.Task.WaitAsync(TempoLimite);

            reparo = Task.Run(() => _scheduler.RepararAsync());
            await _scheduler.ReparoIniciado.Task.WaitAsync(TempoLimite);

            Assert.Equal(0, _scheduler.Reparos);
            Assert.Equal(new[] { job.IdJobAgendado }, _scheduler.Removidos);
            Assert.Single(await ListarJobsAsync());
        }
        finally
        {
            liberarExclusao.TrySetResult();
            var tarefas = new List<Task>();
            if (exclusao != null)
            {
                tarefas.Add(exclusao);
            }

            if (reparo != null)
            {
                tarefas.Add(reparo);
            }

            await Task.WhenAll(tarefas).WaitAsync(TempoLimite);
        }

        Assert.True((await exclusao!).Success);
        Assert.Equal(1, _scheduler.Reparos);
        Assert.Empty(await ListarJobsAsync());
    }

    [Fact]
    public async Task SalvarAsync_QuandoEntreBancoEQuartz_DeveImpedirRepararAsync()
    {
        var sincronizado = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var liberarSalvamento = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _scheduler.Serializacao = _serializacao;
        _scheduler.AoSincronizar = async () =>
        {
            sincronizado.TrySetResult();
            await liberarSalvamento.Task.WaitAsync(TempoLimite);
        };

        Task<ServiceResult<JobAgendadoModel>>? salvamento = null;
        Task<JobSchedulerReparo>? reparo = null;

        try
        {
            salvamento = Task.Run(() => _service.SalvarAsync(NovoJob("Job salvo sob gate"), true));
            await sincronizado.Task.WaitAsync(TempoLimite);

            reparo = Task.Run(() => _scheduler.RepararAsync());
            await _scheduler.ReparoIniciado.Task.WaitAsync(TempoLimite);

            Assert.Equal(0, _scheduler.Reparos);
            Assert.Single(_scheduler.Sincronizados);
            Assert.Single(await ListarJobsAsync());
        }
        finally
        {
            liberarSalvamento.TrySetResult();
            var tarefas = new List<Task>();
            if (salvamento != null)
            {
                tarefas.Add(salvamento);
            }

            if (reparo != null)
            {
                tarefas.Add(reparo);
            }

            await Task.WhenAll(tarefas).WaitAsync(TempoLimite);
        }

        Assert.True((await salvamento!).Success);
        Assert.Equal(1, _scheduler.Reparos);
        Assert.Single(await ListarJobsAsync());
    }

    [Fact]
    public async Task AlternarAtivoAsync_QuandoEntreBancoEQuartz_DeveImpedirRepararAsync()
    {
        await _database.SeedAsync(NovoJob());
        var job = Assert.Single(await ListarJobsAsync());
        var sincronizado = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var liberarAlternancia = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _scheduler.Serializacao = _serializacao;
        _scheduler.AoSincronizar = async () =>
        {
            sincronizado.TrySetResult();
            await liberarAlternancia.Task.WaitAsync(TempoLimite);
        };

        Task<ServiceResult>? alternancia = null;
        Task<JobSchedulerReparo>? reparo = null;

        try
        {
            alternancia = Task.Run(() => _service.AlternarAtivoAsync(job.IdJobAgendado, false));
            await sincronizado.Task.WaitAsync(TempoLimite);

            reparo = Task.Run(() => _scheduler.RepararAsync());
            await _scheduler.ReparoIniciado.Task.WaitAsync(TempoLimite);

            Assert.Equal(0, _scheduler.Reparos);
            Assert.Single(_scheduler.Sincronizados);
            Assert.False(Assert.Single(await ListarJobsAsync()).Ativo);
        }
        finally
        {
            liberarAlternancia.TrySetResult();
            var tarefas = new List<Task>();
            if (alternancia != null)
            {
                tarefas.Add(alternancia);
            }

            if (reparo != null)
            {
                tarefas.Add(reparo);
            }

            await Task.WhenAll(tarefas).WaitAsync(TempoLimite);
        }

        Assert.True((await alternancia!).Success);
        Assert.Equal(1, _scheduler.Reparos);
        Assert.False(Assert.Single(await ListarJobsAsync()).Ativo);
    }

    private sealed class SchedulerFalso : IJobSchedulerService, IJobSchedulerOperacoesInternas
    {
        public List<JobAgendadoModel> Sincronizados { get; } = new();
        public List<int> Removidos { get; } = new();
        public int TentativasRemocao { get; private set; }
        public int Reparos { get; private set; }
        public bool FalharSincronizacao { get; set; }
        public bool FalharRemocao { get; set; }
        public JobSchedulerSerialization? Serializacao { get; set; }
        public Func<Task>? AoSincronizar { get; set; }
        public Func<Task>? AoRemover { get; set; }
        public TaskCompletionSource ReparoIniciado { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Exception Excecao { get; set; } = new InvalidOperationException("Falha interna senha=123");

        public Task SincronizarTodosAsync() => Task.CompletedTask;

        public async Task SincronizarAsync(JobAgendadoModel job)
        {
            Sincronizados.Add(job);
            if (FalharSincronizacao)
            {
                throw Excecao;
            }

            if (AoSincronizar != null)
            {
                await AoSincronizar();
            }
        }

        public async Task RemoverAsync(int idJobAgendado)
        {
            TentativasRemocao++;
            if (FalharRemocao)
            {
                throw Excecao;
            }

            Removidos.Add(idJobAgendado);
            if (AoRemover != null)
            {
                await AoRemover();
            }
        }

        public Task DispararAgoraAsync(int idJobAgendado) => Task.CompletedTask;

        public Task<IReadOnlyDictionary<int, JobAgendamentoInfo>> ObterAgendamentosAsync(IReadOnlyList<int> ids) =>
            Task.FromException<IReadOnlyDictionary<int, JobAgendamentoInfo>>(new NotSupportedException());

        public Task<JobSchedulerDiagnostico> DiagnosticarAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new JobSchedulerDiagnostico());

        public async Task<JobSchedulerReparo> RepararAsync(CancellationToken cancellationToken = default)
        {
            ReparoIniciado.TrySetResult();
            if (Serializacao == null)
            {
                return new JobSchedulerReparo();
            }

            using var posse = await Serializacao.EnterAsync(cancellationToken);
            Reparos++;
            return new JobSchedulerReparo();
        }
    }

    private sealed class SchedulerConsultaFalso : IJobSchedulerConsulta
    {
        public List<int> UltimosIds { get; } = new();
        public DateTimeOffset? ProximaExecucaoUtc { get; set; }

        public Task<IReadOnlyDictionary<int, JobAgendamentoInfo>> ObterAgendamentosAsync(IReadOnlyList<int> ids)
        {
            UltimosIds.Clear();
            UltimosIds.AddRange(ids);
            return Task.FromResult<IReadOnlyDictionary<int, JobAgendamentoInfo>>(ids.ToDictionary(
                id => id,
                id => new JobAgendamentoInfo
                {
                    IdJobAgendado = id,
                    Estado = "Agendado",
                    PossuiTrigger = true,
                    ProximaExecucaoUtc = ProximaExecucaoUtc
                }));
        }
    }

    private sealed class FabricaPersistenciaEspiao : IDbContextFactory<PaperFlowContext>
    {
        private readonly DbContextOptions<PaperFlowContext> _options;
        private readonly Action _aoSalvar;

        public FabricaPersistenciaEspiao(DbContextOptions<PaperFlowContext> options, Action aoSalvar)
        {
            _options = options;
            _aoSalvar = aoSalvar;
        }

        public PaperFlowContext CreateDbContext() => new ContextoPersistenciaEspiao(_options, _aoSalvar);

        public Task<PaperFlowContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class ContextoPersistenciaEspiao : PaperFlowContext
    {
        private readonly Action _aoSalvar;

        public ContextoPersistenciaEspiao(DbContextOptions<PaperFlowContext> options, Action aoSalvar)
            : base(options) => _aoSalvar = aoSalvar;

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            _aoSalvar();
            return base.SaveChangesAsync(cancellationToken);
        }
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
