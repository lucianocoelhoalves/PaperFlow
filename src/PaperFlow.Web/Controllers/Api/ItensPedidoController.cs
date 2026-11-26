using Microsoft.AspNetCore.Mvc;
using PaperFlow.Models;
using PaperFlow.Services;

namespace PaperFlow.Controllers.Api;

[ApiController]
[Route("api/itenspedido")]
public sealed class ItensPedidoController : ControllerBase
{
    private readonly IItemPedidoService _servico;

    public ItensPedidoController(IItemPedidoService servico) => _servico = servico;

    [HttpGet("produtos")]
    public async Task<ActionResult<IReadOnlyList<ProdutoModel>>> ListarProdutos() =>
        Ok(await _servico.ListarProdutosAsync());

    [HttpGet("pedido/{pedidoId:int}")]
    public async Task<ActionResult<IReadOnlyList<ItemPedidoModel>>> Listar(int pedidoId) =>
        Ok(await _servico.ListarAsync(pedidoId));

    [HttpGet("{pedidoId:int}/{produtoId:int}")]
    public async Task<ActionResult<ItemPedidoModel>> Obter(int pedidoId, int produtoId)
    {
        var item = await _servico.ObterAsync(pedidoId, produtoId);
        return item == null ? NotFound() : Ok(item);
    }

    [HttpPost]
    public async Task<ApiResult> Salvar([FromBody] SalvarItemPedidoRequest item) =>
        (await _servico.SalvarAsync(item ?? new SalvarItemPedidoRequest())).ToApiResult();

    [HttpDelete("{pedidoId:int}/{produtoId:int}")]
    public async Task<ApiResult> Excluir(int pedidoId, int produtoId) =>
        (await _servico.ExcluirAsync(pedidoId, produtoId)).ToApiResult();
}
