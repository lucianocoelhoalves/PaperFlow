using Microsoft.AspNetCore.Mvc;
using PaperFlow.Services;
using PaperFlow.Services.Enums;
using PaperFlow.Validators;

namespace PaperFlow.Controllers.Api;

[ApiController]
[Route("api/dashboard")]
public sealed class DashboardController : ControllerBase
{
    private readonly IDashboardService _servico;
    private readonly DashboardPeriodoValidator _validadorPeriodo;

    public DashboardController(IDashboardService servico, DashboardPeriodoValidator validadorPeriodo)
    {
        _servico = servico;
        _validadorPeriodo = validadorPeriodo;
    }

    [HttpGet]
    public async Task<ActionResult<DashboardData>> Obter(
        [FromQuery] DashboardPeriodo periodo = DashboardPeriodo.Hoje,
        [FromQuery] DateTime? dataInicial = null,
        [FromQuery] DateTime? dataFinal = null)
    {
        var erros = _validadorPeriodo.Validate(periodo, dataInicial, dataFinal);
        if (erros.HasErrors)
        {
            return BadRequest(DashboardPeriodoValidator.ObterPrimeiraMensagem(erros));
        }

        return Ok(await _servico.ObterAsync(periodo, dataInicial, dataFinal));
    }
}
