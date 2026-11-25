using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using PaperFlow.Controllers.Api;
using PaperFlow.Models;
using PaperFlow.Services;

namespace PaperFlow.Tests;

public class JobsAgendadosControllerTests
{
    [Fact]
    public async Task Executar_QuandoDispararFalha_DeveRetornarFalhaSemDetalhesDaExcecao()
    {
        var agendamentos = new JobSchedulerDispatchFalso(new InvalidOperationException("senha-secreta"));
        var jobs = new JobAgendadoServiceFalso { Job = new JobAgendadoModel { IdJobAgendado = 7, Ativo = true } };
        var controller = CriarController(agendamentos, jobs: jobs);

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
        var agendamentos = new JobSchedulerDispatchFalso(null);
        var jobs = new JobAgendadoServiceFalso { Job = new JobAgendadoModel { IdJobAgendado = 11, Ativo = true } };
        var controller = CriarController(agendamentos, jobs: jobs);

        var resultado = await controller.Executar(11);

        Assert.True(resultado.Success);
        Assert.Equal("Execução solicitada com sucesso.", resultado.Message);
        Assert.Empty(resultado.Errors);
        Assert.Equal(1, agendamentos.ChamadasDisparar);
        Assert.Equal(11, agendamentos.UltimoId);
    }

    [Fact]
    public async Task Executar_QuandoJobInativo_DeveRetornarFalhaSemDisparar()
    {
        var agendamentos = new JobSchedulerDispatchFalso(null);
        var jobs = new JobAgendadoServiceFalso { Job = new JobAgendadoModel { IdJobAgendado = 5, Ativo = false } };
        var controller = CriarController(agendamentos, jobs: jobs);

        var resultado = await controller.Executar(5);

        Assert.False(resultado.Success);
        Assert.Equal("Não é possível executar um job inativo.", resultado.Message);
        Assert.Equal(0, agendamentos.ChamadasDisparar);
    }

    [Fact]
    public async Task Executar_QuandoJobNaoEncontrado_DeveRetornarFalhaSemDisparar()
    {
        var agendamentos = new JobSchedulerDispatchFalso(null);
        var jobs = new JobAgendadoServiceFalso { Job = null };
        var controller = CriarController(agendamentos, jobs: jobs);

        var resultado = await controller.Executar(99);

        Assert.False(resultado.Success);
        Assert.Equal("Job agendado não encontrado.", resultado.Message);
        Assert.Equal(0, agendamentos.ChamadasDisparar);
    }

    [Fact]
    public async Task Execucoes_DeveUtilizarInterfaceDeConsulta()
    {
        var execucoes = new JobExecucaoConsultaFalso();
        var controller = CriarController(new JobSchedulerDispatchFalso(null), execucoes);

        var resultado = await controller.Execucoes(17);

        Assert.Equal(17, execucoes.UltimoId);
        var ok = Assert.IsType<OkObjectResult>(resultado.Result);
        Assert.Same(execucoes.Execucoes, ok.Value);
    }

    [Fact]
    public void Construtor_DeveDependerDaConsultaDeExecucao()
    {
        var parametros = typeof(JobsAgendadosController).GetConstructors().Single().GetParameters();

        Assert.Equal(typeof(IJobExecucaoConsulta), parametros[1].ParameterType);
    }

    [Fact]
    public void Construtor_DeveDependerExclusivamenteDaInterfaceDeDispatch()
    {
        var parametros = typeof(JobsAgendadosController).GetConstructors().Single().GetParameters();

        Assert.Equal(typeof(IJobSchedulerDispatch), parametros[2].ParameterType);
        Assert.DoesNotContain(parametros, parametro => parametro.ParameterType == typeof(IJobSchedulerService));
    }

    [Fact]
    public void Executar_DeveManterRotaEEnvelope()
    {
        var metodo = typeof(JobsAgendadosController).GetMethod(nameof(JobsAgendadosController.Executar))!;
        var rota = (HttpPostAttribute)Assert.Single(
            metodo.GetCustomAttributes(typeof(HttpPostAttribute), inherit: false));
        var rotaControlador = (RouteAttribute)Assert.Single(
            typeof(JobsAgendadosController).GetCustomAttributes(typeof(RouteAttribute), inherit: false));
        var resposta = (ProducesResponseTypeAttribute)Assert.Single(
            metodo.GetCustomAttributes(typeof(ProducesResponseTypeAttribute), inherit: false));

        Assert.Equal("{id:int}/executar", rota.Template);
        Assert.Equal("api/jobsagendados", rotaControlador.Template);
        Assert.Equal(typeof(ApiResult), resposta.Type);
        Assert.Equal(StatusCodes.Status200OK, resposta.StatusCode);
    }

    private static JobsAgendadosController CriarController(
        IJobSchedulerDispatch agendamentos,
        IJobExecucaoConsulta? execucoes = null,
        JobAgendadoServiceFalso? jobs = null) =>
        new(jobs ?? new JobAgendadoServiceFalso(), execucoes ?? new JobExecucaoConsultaFalso(), agendamentos);

    private sealed class JobAgendadoServiceFalso : IJobAgendadoService
    {
        public JobAgendadoModel? Job { get; init; }

        public Task<IReadOnlyList<JobAgendadoModel>> ListarAsync() =>
            Task.FromResult<IReadOnlyList<JobAgendadoModel>>(Array.Empty<JobAgendadoModel>());

        public Task<IReadOnlyDictionary<int, string>> ObterEstadosAsync() =>
            Task.FromResult<IReadOnlyDictionary<int, string>>(new Dictionary<int, string>());

        public Task<JobAgendadoModel> ObterAsync(int id) => Task.FromResult(Job!);

        public Task<ServiceResult<JobAgendadoModel>> SalvarAsync(JobAgendadoModel job, bool inclusao) =>
            Task.FromResult(ServiceResult<JobAgendadoModel>.Ok(job));

        public Task<ServiceResult> ExcluirAsync(int id) => Task.FromResult(ServiceResult.Ok());

        public Task<ServiceResult> AlternarAtivoAsync(int id, bool ativo) => Task.FromResult(ServiceResult.Ok());

        public Task<JobPainelModel> ObterPainelAsync() => Task.FromResult(new JobPainelModel());
    }

    private sealed class JobExecucaoConsultaFalso : IJobExecucaoConsulta
    {
        public IReadOnlyList<JobExecucaoModel> Execucoes { get; init; } = Array.Empty<JobExecucaoModel>();

        public int? UltimoId { get; private set; }

        public Task<IReadOnlyList<JobExecucaoModel>> ListarAsync(int jobAgendadoId)
        {
            UltimoId = jobAgendadoId;
            return Task.FromResult(Execucoes);
        }
    }

    private sealed class JobSchedulerDispatchFalso : IJobSchedulerDispatch
    {
        private readonly Exception? _falha;

        public JobSchedulerDispatchFalso(Exception? falha) => _falha = falha;

        public int ChamadasDisparar { get; private set; }

        public int UltimoId { get; private set; }

        public Task DispararAgoraAsync(int idJobAgendado)
        {
            ChamadasDisparar++;
            UltimoId = idJobAgendado;
            return _falha == null ? Task.CompletedTask : Task.FromException(_falha);
        }
    }
}
