using Microsoft.AspNetCore.Mvc;
using PaperFlow.Models;
using PaperFlow.Services;

namespace PaperFlow.Controllers.Api;

[ApiController]
[Route("api/enderecos")]
public sealed class EnderecosController : ControllerBase
{
    private readonly IEnderecoService _servico;

    public EnderecosController(IEnderecoService servico) => _servico = servico;

    [HttpGet("cliente/{clienteId:int}")]
    public async Task<ActionResult<IReadOnlyList<EnderecoModel>>> Listar(int clienteId) =>
        Ok(await _servico.ListarAsync(clienteId));

    [HttpGet("cliente/{clienteId:int}/dados")]
    public async Task<ActionResult<ClienteModel>> ObterCliente(int clienteId)
    {
        var cliente = await _servico.ObterClienteAsync(clienteId);
        return cliente == null ? NotFound() : Ok(cliente);
    }

    [HttpGet("{clienteId:int}/{enderecoId:int}")]
    public async Task<ActionResult<EnderecoModel>> Obter(int clienteId, int enderecoId)
    {
        var endereco = await _servico.ObterAsync(clienteId, enderecoId);
        return endereco == null ? NotFound() : Ok(endereco);
    }

    [HttpPost("cliente/{clienteId:int}")]
    public async Task<ApiResult> Salvar(int clienteId, [FromBody] EnderecoModel endereco)
    {
        if (endereco is null)
        {
            return ServiceResult.Fail("Requisição inválida.").ToApiResult();
        }

        return (await _servico.SalvarAsync(clienteId, endereco)).ToApiResult();
    }

    [HttpDelete("cliente/{clienteId:int}/{enderecoId:int}")]
    public async Task<ApiResult> Excluir(int clienteId, int enderecoId) =>
        (await _servico.ExcluirAsync(clienteId, enderecoId)).ToApiResult();
}
