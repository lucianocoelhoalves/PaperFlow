using PaperFlow.Controllers.Api;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;

namespace PaperFlow.Tests;

public class JobsAgendadosControllerTests
{
    [Fact]
    public async Task Executar_QuandoDispararFalha_DeveRetornarFalhaSemDetalhesDaExcecao()
    {
        var agendamentos = new JobSchedulerFalso(new InvalidOperationException("senha-secreta"));
        var controller = CriarController(agendamentos);

        var resultado = await controller.Executar(7);

        Assert.False(resultado.Success);
        Assert.Equal("Não foi possível solicitar a execução.", resultado.Message);
        Assert.DoesNotContain("senha-secreta", resultado.Message);
        Assert.Empty(resultado.Errors);
        Assert.Equal(1, agendamentos.ChamadasDisparar);
        Assert.Equal(7, agendamentos.UltimoId);
    }

    [Fact]
    public async Task Executar_QuandoDispararSucesso_DeveRetornarSucesso()
    {
        var agendamentos = new JobSchedulerFalso(null);
        var controller = CriarController(agendamentos);

        var resultado = await controller.Executar(11);

        Assert.True(resultado.Success);
        Assert.Equal("Execução solicitada com sucesso.", resultado.Message);
        Assert.Empty(resultado.Errors);
        Assert.Equal(1, agendamentos.ChamadasDisparar);
        Assert.Equal(11, agendamentos.UltimoId);
    }

    private static JobsAgendadosController CriarController(IJobSchedulerService agendamentos) =>
        new(new JobAgendadoServiceFalso(), new JobExecucaoServiceFalso(), agendamentos);

    private sealed class JobAgendadoServiceFalso : IJobAgendadoService
    {
        public Task<IReadOnlyList<JobAgendadoModel>> ListarAsync() =>
            Task.FromResult<IReadOnlyList<JobAgendadoModel>>(Array.Empty<JobAgendadoModel>());

        public Task<IReadOnlyDictionary<int, string>> ObterEstadosAsync() =>
            Task.FromResult<IReadOnlyDictionary<int, string>>(new Dictionary<int, string>());

        public Task<JobAgendadoModel> ObterAsync(int id) => Task.FromResult<JobAgendadoModel>(null!);

        public Task<ServiceResult<JobAgendadoModel>> SalvarAsync(JobAgendadoModel job, bool inclusao) =>
            Task.FromResult(ServiceResult<JobAgendadoModel>.Ok(job));

        public Task<ServiceResult> ExcluirAsync(int id) => Task.FromResult(ServiceResult.Ok());

        public Task<ServiceResult> AlternarAtivoAsync(int id, bool ativo) => Task.FromResult(ServiceResult.Ok());

        public Task<JobPainelModel> ObterPainelAsync() => Task.FromResult(new JobPainelModel());
    }

    private sealed class JobExecucaoServiceFalso : IJobExecucaoService
    {
        public Task<ServiceResult<JobExecucaoModel>> IniciarAsync(
            int idJobAgendado,
            DateTime dataReferencia,
            JobAgendadoOrigem origem,
            string jobTrigger) =>
            Task.FromResult(ServiceResult<JobExecucaoModel>.Fail("Não implementado."));

        public Task<ServiceResult> ConcluirAsync(int idJobExecucao, JobExecucaoConclusao conclusao) =>
            Task.FromResult(ServiceResult.Fail("Não implementado."));

        public Task<ServiceResult> FalharAsync(int idJobExecucao, string motivo) =>
            Task.FromResult(ServiceResult.Fail("Não implementado."));

        public Task<ServiceResult> FalharAsync(int idJobExecucao, JobExecucaoResultado resultado) =>
            Task.FromResult(ServiceResult.Fail("Não implementado."));

        public Task<ServiceResult> CancelarAsync(int idJobExecucao) =>
            Task.FromResult(ServiceResult.Fail("Não implementado."));

        public Task<ServiceResult> RegistrarEmailAsync(
            int idJobExecucao,
            string destinatario,
            string assunto,
            JobEmailStatus status,
            string erro) =>
            Task.FromResult(ServiceResult.Fail("Não implementado."));

        public Task<IReadOnlyList<JobExecucaoModel>> ListarAsync(int idJobAgendado) =>
            Task.FromResult<IReadOnlyList<JobExecucaoModel>>(Array.Empty<JobExecucaoModel>());

        public Task RecuperarExecucoesInterrompidasAsync() => Task.CompletedTask;
    }

    private sealed class JobSchedulerFalso : IJobSchedulerService
    {
        private readonly Exception? _falha;

        public JobSchedulerFalso(Exception? falha) => _falha = falha;

        public int ChamadasDisparar { get; private set; }

        public int UltimoId { get; private set; }

        public Task SincronizarTodosAsync() => Task.CompletedTask;

        public Task SincronizarAsync(JobAgendadoModel job) => Task.CompletedTask;

        public Task RemoverAsync(int idJobAgendado) => Task.CompletedTask;

        public Task DispararAgoraAsync(int idJobAgendado)
        {
            ChamadasDisparar++;
            UltimoId = idJobAgendado;
            return _falha == null ? Task.CompletedTask : Task.FromException(_falha);
        }

        public Task<IReadOnlyDictionary<int, JobAgendamentoInfo>> ObterAgendamentosAsync(IReadOnlyList<int> ids) =>
            Task.FromResult<IReadOnlyDictionary<int, JobAgendamentoInfo>>(
                new Dictionary<int, JobAgendamentoInfo>());

        public Task<JobSchedulerDiagnostico> DiagnosticarAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new JobSchedulerDiagnostico());

        public Task<JobSchedulerReparo> RepararAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new JobSchedulerReparo());
    }
}
