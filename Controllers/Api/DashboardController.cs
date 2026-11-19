using Microsoft.AspNetCore.Mvc;
using PaperFlow.Services;

namespace PaperFlow.Controllers.Api;

[ApiController]
[Route("api/dashboard")]
public sealed class DashboardController : ControllerBase
{
    private readonly IDashboardService _servico;

    public DashboardController(IDashboardService servico) => _servico = servico;

    [HttpGet]
    public async Task<ActionResult<DashboardData>> Obter([FromQuery] DashboardPeriodo periodo = DashboardPeriodo.Hoje) =>
        Ok(await _servico.ObterAsync(periodo));
}
