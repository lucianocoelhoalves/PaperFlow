using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using PaperFlow.Controllers.Api;
using PaperFlow.Services;
using PaperFlow.Services.Enums;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class DashboardControllerTests
{
    [Fact]
    public async Task Obter_PersonalizadoSemDatas_DeveRetornarBadRequestComMensagemDaApplication()
    {
        var servico = new DashboardServiceFalso();
        var controller = new DashboardController(servico, new DashboardPeriodoValidator());

        var resultado = await controller.Obter(DashboardPeriodo.Personalizado);

        var badRequest = Assert.IsType<BadRequestObjectResult>(resultado.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
        Assert.Equal(
            "Informe a data inicial e a data final do período personalizado.",
            badRequest.Value);
        Assert.Equal(0, servico.ChamadasObterAsync);
    }

    [Fact]
    public async Task Obter_PersonalizadoComDatasInvertidas_DeveRetornarBadRequestComMensagemDaApplication()
    {
        var servico = new DashboardServiceFalso();
        var controller = new DashboardController(servico, new DashboardPeriodoValidator());

        var resultado = await controller.Obter(
            DashboardPeriodo.Personalizado,
            new DateTime(2026, 11, 20),
            new DateTime(2026, 11, 19));

        var badRequest = Assert.IsType<BadRequestObjectResult>(resultado.Result);
        Assert.Equal("A data inicial não pode ser maior que a data final.", badRequest.Value);
        Assert.Equal(0, servico.ChamadasObterAsync);
    }

    [Fact]
    public async Task Obter_PeriodoValido_DeveRetornarOkComDadosDoServico()
    {
        var servico = new DashboardServiceFalso();
        var controller = new DashboardController(servico, new DashboardPeriodoValidator());

        var resultado = await controller.Obter(
            DashboardPeriodo.Personalizado,
            new DateTime(2026, 11, 1),
            new DateTime(2026, 11, 19));

        var ok = Assert.IsType<OkObjectResult>(resultado.Result);
        Assert.Equal(StatusCodes.Status200OK, ok.StatusCode);
        Assert.Same(servico.Dados, ok.Value);
        Assert.Equal(1, servico.ChamadasObterAsync);
    }

    private sealed class DashboardServiceFalso : IDashboardService
    {
        public int ChamadasObterAsync { get; private set; }

        public DashboardData Dados { get; } = new();

        public DashboardIntervalo ObterIntervalo(
            DashboardPeriodo periodo,
            DateTime? dataInicial = null,
            DateTime? dataFinal = null) => throw new NotSupportedException();

        public Task<DashboardData> ObterAsync(
            DashboardPeriodo periodo,
            DateTime? dataInicial = null,
            DateTime? dataFinal = null)
        {
            ChamadasObterAsync++;
            return Task.FromResult(Dados);
        }
    }
}
