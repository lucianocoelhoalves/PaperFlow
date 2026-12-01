using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using PaperFlow.Models;
using PaperFlow.Services;

namespace PaperFlow.Controllers.Api;

[ApiController]
[Route("api/jobsagendados")]
public sealed class JobsAgendadosController : ControllerBase
{
    private readonly IJobAgendadoService _jobs;
    private readonly IJobExecucaoConsulta _execucoes;
    private readonly IJobSchedulerDispatch _agendamentos;

    public JobsAgendadosController(
        IJobAgendadoService jobs,
        IJobExecucaoConsulta execucoes,
        IJobSchedulerDispatch agendamentos)
    {
        _jobs = jobs;
        _execucoes = execucoes;
        _agendamentos = agendamentos;
    }

    [HttpGet]
    [EndpointSummary("Listar jobs agendados")]
    [EndpointDescription("Retorna os jobs agendados e os indicadores do painel.")]
    [ProducesResponseType(typeof(JobsAgendadosListaModel), StatusCodes.Status200OK)]
    public async Task<ActionResult<JobsAgendadosListaModel>> Listar() => new JobsAgendadosListaModel
    {
        Jobs = await _jobs.ListarAsync(),
        Painel = await _jobs.ObterPainelAsync()
    };

    [HttpGet("estados")]
    [EndpointSummary("Consultar estado dos jobs agendados")]
    [EndpointDescription("Retorna o estado atual de cada job, incluindo execuções em andamento.")]
    [ProducesResponseType(typeof(IReadOnlyDictionary<int, string>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyDictionary<int, string>>> Estados() =>
        Ok(await _jobs.ObterEstadosAsync());

    [HttpGet("{id:int}")]
    [EndpointSummary("Consultar job agendado")]
    [ProducesResponseType(typeof(JobAgendadoModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<JobAgendadoModel>> Obter([FromRoute, BindRequired] int id)
    {
        var job = await _jobs.ObterAsync(id);
        return job == null ? NotFound() : Ok(job);
    }

    [HttpPost]
    [EndpointSummary("Cadastrar job agendado")]
    [ProducesResponseType(typeof(ApiResult<JobAgendadoModel>), StatusCodes.Status200OK)]
    public async Task<ApiResult<JobAgendadoModel>> Salvar([FromBody] JobAgendadoModel job)
    {
        if (job is null)
        {
            return ServiceResult<JobAgendadoModel>.Fail("Requisição inválida.").ToApiResult();
        }

        return (await _jobs.SalvarAsync(job, inclusao: true)).ToApiResult();
    }

    [HttpPut("{id:int}")]
    [EndpointSummary("Alterar job agendado")]
    [ProducesResponseType(typeof(ApiResult<JobAgendadoModel>), StatusCodes.Status200OK)]
    public async Task<ApiResult<JobAgendadoModel>> Alterar(
        [FromRoute, BindRequired] int id,
        [FromBody] JobAgendadoModel job)
    {
        if (job is null)
        {
            return ServiceResult<JobAgendadoModel>.Fail("Requisição inválida.").ToApiResult();
        }

        job.IdJobAgendado = id;
        return (await _jobs.SalvarAsync(job, inclusao: false)).ToApiResult();
    }

    [HttpDelete("{id:int}")]
    [EndpointSummary("Excluir job agendado")]
    [ProducesResponseType(typeof(ApiResult), StatusCodes.Status200OK)]
    public async Task<ApiResult> Excluir([FromRoute, BindRequired] int id) =>
        (await _jobs.ExcluirAsync(id)).ToApiResult();

    [HttpPost("{id:int}/alternar")]
    [EndpointSummary("Ativar ou desativar job agendado")]
    [ProducesResponseType(typeof(ApiResult), StatusCodes.Status200OK)]
    public async Task<ApiResult> Alternar(
        [FromRoute, BindRequired] int id,
        [FromBody] JobAlternarRequest request)
    {
        if (request is null)
        {
            return ServiceResult.Fail("Requisição inválida.").ToApiResult();
        }

        return (await _jobs.AlternarAtivoAsync(id, request.Ativo)).ToApiResult();
    }

    [HttpPost("{id:int}/executar")]
    [EndpointSummary("Executar job agora")]
    [ProducesResponseType(typeof(ApiResult), StatusCodes.Status200OK)]
    public async Task<ApiResult> Executar([FromRoute, BindRequired] int id)
    {
        var job = await _jobs.ObterAsync(id);
        if (job == null)
        {
            return ApiResultExtensions.ToApiResult(ServiceResult.Fail("Job agendado não encontrado."));
        }

        if (!job.Ativo)
        {
            return ApiResultExtensions.ToApiResult(ServiceResult.Fail("Não é possível executar um job inativo."));
        }

        try
        {
            await _agendamentos.DispararAgoraAsync(id);
            return ApiResultExtensions.ToApiResult(ServiceResult.Ok("Execução solicitada com sucesso."));
        }
        catch (Exception)
        {
            return ApiResultExtensions.ToApiResult(ServiceResult.Fail("Não foi possível solicitar a execução."));
        }
    }

    [HttpGet("{id:int}/execucoes")]
    [EndpointSummary("Consultar histórico de execuções")]
    [ProducesResponseType(typeof(IReadOnlyList<JobExecucaoModel>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<JobExecucaoModel>>> Execucoes([FromRoute, BindRequired] int id) =>
        Ok(await _execucoes.ListarAsync(id));
}
