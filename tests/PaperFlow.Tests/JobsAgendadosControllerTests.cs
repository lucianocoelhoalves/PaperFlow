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
    public async Task Salvar_ComJobNulo_DeveRetornarApiResultDeFalha()
    {
        var jobs = new JobAgendadoServiceFalso();
        var controller = CriarController(new JobSchedulerDispatchFalso(null), jobs: jobs);

        var resultado = await controller.Salvar(null!);

        Assert.False(resultado.Success);
        Assert.Equal("Requisição inválida.", resultado.Message);
        Assert.Empty(resultado.Errors);
        Assert.Equal(0, jobs.SalvarChamadas);
    }

    [Fact]
    public async Task Alterar_ComJobNulo_DeveRetornarApiResultDeFalha()
    {
        var jobs = new JobAgendadoServiceFalso();
        var controller = CriarController(new JobSchedulerDispatchFalso(null), jobs: jobs);

        var resultado = await controller.Alterar(7, null!);

        Assert.False(resultado.Success);
        Assert.Equal("Requisição inválida.", resultado.Message);
        Assert.Empty(resultado.Errors);
        Assert.Equal(0, jobs.SalvarChamadas);
    }

    [Fact]
    public async Task Alternar_ComRequestNulo_DeveRetornarApiResultDeFalha()
    {
        var jobs = new JobAgendadoServiceFalso();
        var controller = CriarController(new JobSchedulerDispatchFalso(null), jobs: jobs);

        var resultado = await controller.Alternar(7, null!);

        Assert.False(resultado.Success);
        Assert.Equal("Requisição inválida.", resultado.Message);
        Assert.Empty(resultado.Errors);
        Assert.Equal(0, jobs.AlternarChamadas);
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

    private static JobsAgendadosController CriarController(
        IJobSchedulerDispatch agendamentos,
        IJobExecucaoConsulta? execucoes = null,
        JobAgendadoServiceFalso? jobs = null) =>
        new(jobs ?? new JobAgendadoServiceFalso(), execucoes ?? new JobExecucaoConsultaFalso(), agendamentos);

}
