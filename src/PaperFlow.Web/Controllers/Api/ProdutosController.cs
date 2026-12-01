using Microsoft.AspNetCore.Mvc;
using PaperFlow.Models;
using PaperFlow.Services;

namespace PaperFlow.Controllers.Api;

[ApiController]
[Route("api/produtos")]
public sealed class ProdutosController : ControllerBase
{
    private readonly IProdutoService _servico;

    public ProdutosController(IProdutoService servico) => _servico = servico;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ProdutoModel>>> Listar() =>
        Ok(await _servico.ListarAsync());

    [HttpGet("categorias")]
    public async Task<ActionResult<IReadOnlyList<CategoriaModel>>> ListarCategorias() =>
        Ok(await _servico.ListarCategoriasAsync());

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ProdutoModel>> Obter(int id)
    {
        var produto = await _servico.ObterAsync(id);
        return produto == null ? NotFound() : Ok(produto);
    }

    [HttpPost]
    public async Task<ApiResult> Salvar([FromBody] ProdutoModel produto)
    {
        if (produto is null)
        {
            return ServiceResult.Fail("Requisição inválida.").ToApiResult();
        }

        return (await _servico.SalvarAsync(produto)).ToApiResult();
    }

    [HttpPut("{id:int}")]
    public async Task<ApiResult> Alterar(int id, [FromBody] ProdutoModel produto)
    {
        if (produto is null)
        {
            return ServiceResult.Fail("Requisição inválida.").ToApiResult();
        }

        produto.IdProduto = id;
        return (await _servico.SalvarAsync(produto)).ToApiResult();
    }

    [HttpDelete("{id:int}")]
    public async Task<ApiResult> Excluir(int id) =>
        (await _servico.ExcluirAsync(id)).ToApiResult();
}
