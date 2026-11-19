using Microsoft.AspNetCore.Mvc;
using PaperFlow.Models;
using PaperFlow.Services;

namespace PaperFlow.Controllers.Api;

public sealed class CriarPedidoRequest
{
    public int ClienteId { get; set; }
    public DateTime? DataPrevisaoEntrega { get; set; }
    public IReadOnlyList<ItemPedidoModel> Itens { get; set; } = new List<ItemPedidoModel>();
}

public sealed class PrevisaoEntregaRequest
{
    public DateTime? DataPrevisaoEntrega { get; set; }
}

public sealed class EntregarPedidoRequest
{
    public DateTime? DataEntrega { get; set; }
}

public sealed class ReabrirPedidoRequest
{
    public string Motivo { get; set; }
}

[ApiController]
[Route("api/pedidos")]
public sealed class PedidosController : ControllerBase
{
    private readonly IPedidoService _servico;

    public PedidosController(IPedidoService servico) => _servico = servico;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<PedidoModel>>> Listar() =>
        Ok(await _servico.ListarAsync());

    [HttpGet("cliente/{clienteId:int}")]
    public async Task<ActionResult<IReadOnlyList<PedidoModel>>> ListarPorCliente(int clienteId) =>
        Ok(await _servico.ListarPorClienteAsync(clienteId));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<PedidoModel>> Obter(int id)
    {
        var pedido = await _servico.ObterAsync(id);
        return pedido == null ? NotFound() : Ok(pedido);
    }

    [HttpPost]
    public async Task<ApiResult<PedidoModel>> Criar([FromBody] CriarPedidoRequest request) =>
        (await _servico.CriarOuObterAbertoAsync(request.ClienteId, request.DataPrevisaoEntrega, request.Itens)).ToApiResult();

    [HttpPut("{id:int}/previsao-entrega")]
    public async Task<ApiResult> AtualizarPrevisaoEntrega(int id, [FromBody] PrevisaoEntregaRequest request) =>
        (await _servico.AtualizarPrevisaoEntregaAsync(id, request.DataPrevisaoEntrega)).ToApiResult();

    [HttpDelete("{id:int}")]
    public async Task<ApiResult> Excluir(int id) =>
        (await _servico.ExcluirAsync(id)).ToApiResult();

    [HttpPost("{id:int}/fechar")]
    public async Task<ApiResult> Fechar(int id) =>
        (await _servico.FecharAsync(id)).ToApiResult();

    [HttpPost("{id:int}/entregar")]
    public async Task<ApiResult> Entregar(int id, [FromBody] EntregarPedidoRequest request) =>
        (await _servico.EntregarAsync(id, request?.DataEntrega)).ToApiResult();

    [HttpPost("{id:int}/reabrir")]
    public async Task<ApiResult> Reabrir(int id, [FromBody] ReabrirPedidoRequest request) =>
        (await _servico.ReabrirAsync(id, request?.Motivo)).ToApiResult();
}
