using Microsoft.AspNetCore.Mvc;
using PaperFlow.Services;
using PaperFlow.Services.Enums;

namespace PaperFlow.Controllers.Api;

[ApiController]
[Route("api/dashboard")]
public sealed class DashboardController : ControllerBase
{
    private readonly IDashboardService _servico;

    public DashboardController(IDashboardService servico) => _servico = servico;

    [HttpGet]
    public async Task<ActionResult<DashboardData>> Obter(
        [FromQuery] DashboardPeriodo periodo = DashboardPeriodo.Hoje,
        [FromQuery] DateTime? dataInicial = null,
        [FromQuery] DateTime? dataFinal = null)
    {
        if (periodo == DashboardPeriodo.Personalizado)
        {
            if (!dataInicial.HasValue || !dataFinal.HasValue)
            {
                return BadRequest("Informe a data inicial e a data final do período personalizado.");
            }

            if (dataInicial.Value.Date > dataFinal.Value.Date)
            {
                return BadRequest("A data inicial não pode ser maior que a data final.");
            }
        }

        return Ok(await _servico.ObterAsync(periodo, dataInicial, dataFinal));
    }
}
