
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using PaperFlow.Models;
using PaperFlow.Services;

namespace PaperFlow.Controllers.Api;

/// <summary>
/// Gerencia as operações de consulta, cadastro, alteração e exclusão de clientes.
/// </summary>
[ApiController]
[Route("api/clientes")]
public sealed class ClientesController : ControllerBase
{
    private readonly IClienteService _servico;

    public ClientesController(IClienteService servico) => _servico = servico;

    /// <summary>
    /// Lista todos os clientes cadastrados.
    /// </summary>
    /// <remarks>
    /// Retorna os clientes ordenados pelo nome.
    /// A propriedade PodeExcluir indica se o cliente não possui pedidos ou endereços vinculados.
    /// </remarks>
    /// <returns>Lista de clientes cadastrados.</returns>
    [HttpGet]
    [EndpointSummary("Listar clientes")]
    [EndpointDescription("Retorna todos os clientes cadastrados no PaperFlow, ordenados pelo nome.")]
    [ProducesResponseType(typeof(IReadOnlyList<ClienteModel>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ClienteModel>>> Listar() =>
        Ok(await _servico.ListarAsync());

    /// <summary>
    /// Consulta um cliente pelo identificador.
    /// </summary>
    /// <param name="id">Identificador do cliente.</param>
    /// <returns>Dados do cliente encontrado.</returns>
    [HttpGet("{id:int}")]
    [EndpointSummary("Consultar cliente")]
    [EndpointDescription("Retorna os dados de um cliente a partir do seu identificador.")]
    [ProducesResponseType(typeof(ClienteModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClienteModel>> Obter(
        [FromRoute, BindRequired] int id)
    {
        var cliente = await _servico.ObterAsync(id);
        return cliente == null ? NotFound() : Ok(cliente);
    }

    /// <summary>
    /// Cadastra um novo cliente.
    /// </summary>
    /// <param name="cliente">Dados do cliente a ser cadastrado.</param>
    /// <returns>Resultado da operação.</returns>
    /// <remarks>
    /// As validações são realizadas pelo ClienteValidator.
    /// Falhas de validação ou persistência são informadas pelo objeto ApiResult.
    /// </remarks>
    [HttpPost]
    [EndpointSummary("Cadastrar cliente")]
    [EndpointDescription("Cadastra um novo cliente.")]
    [ProducesResponseType(typeof(ApiResult), StatusCodes.Status200OK)]
    public async Task<ApiResult> Salvar(
        [FromBody] ClienteModel cliente)
    {
        if (cliente is null)
        {
            return ServiceResult.Fail("Requisição inválida.").ToApiResult();
        }

        return (await _servico.SalvarAsync(cliente, inclusao: true)).ToApiResult();
    }

    /// <summary>
    /// Altera os dados de um cliente existente.
    /// </summary>
    /// <param name="id">Identificador do cliente a ser alterado.</param>
    /// <param name="cliente">Novos dados do cliente.</param>
    /// <returns>Resultado da operação.</returns>
    /// <remarks>
    /// O identificador informado na rota é atribuído à propriedade IdUsuario do modelo.
    /// Falhas de validação, inexistência do cliente ou persistência são informadas pelo objeto ApiResult.
    /// </remarks>
    [HttpPut("{id:int}")]
    [EndpointSummary("Alterar cliente")]
    [EndpointDescription("Atualiza os dados de um cliente existente, utilizando o identificador informado na rota.")]
    [ProducesResponseType(typeof(ApiResult), StatusCodes.Status200OK)]
    public async Task<ApiResult> Alterar(
        [FromRoute, BindRequired] int id,
        [FromBody] ClienteModel cliente)
    {
        if (cliente is null)
        {
            return ServiceResult.Fail("Requisição inválida.").ToApiResult();
        }

        cliente.IdUsuario = id;
        return (await _servico.SalvarAsync(cliente, inclusao: false)).ToApiResult();
    }

    /// <summary>
    /// Exclui um cliente.
    /// </summary>
    /// <param name="id">Identificador do cliente a ser excluído.</param>
    /// <returns>Resultado da operação.</returns>
    /// <remarks>
    /// A exclusão não é permitida quando existem pedidos ou endereços vinculados ao cliente.
    /// Falhas de operação são informadas pelo objeto ApiResult.
    /// </remarks>
    [HttpDelete("{id:int}")]
    [EndpointSummary("Excluir cliente")]
    [EndpointDescription("Exclui um cliente, desde que não existam pedidos ou endereços vinculados.")]
    [ProducesResponseType(typeof(ApiResult), StatusCodes.Status200OK)]
    public async Task<ApiResult> Excluir(
        [FromRoute, BindRequired] int id) =>
        (await _servico.ExcluirAsync(id)).ToApiResult();
}
