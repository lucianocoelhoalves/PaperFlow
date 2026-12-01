using Microsoft.AspNetCore.Mvc;
using PaperFlow.Models;
using PaperFlow.Services;

namespace PaperFlow.Controllers.Api;

[ApiController]
[Route("api/categorias")]
public sealed class CategoriasController : ControllerBase
{
    private readonly ICategoriaService _servico;

    public CategoriasController(ICategoriaService servico) => _servico = servico;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CategoriaModel>>> Listar() =>
        Ok(await _servico.ListarAsync());

    [HttpGet("{id:int}")]
    public async Task<ActionResult<CategoriaModel>> Obter(int id)
    {
        var categoria = await _servico.ObterAsync(id);
        return categoria == null ? NotFound() : Ok(categoria);
    }

    [HttpPost]
    public async Task<ApiResult> Salvar([FromBody] CategoriaModel categoria)
    {
        if (categoria is null)
        {
            return ServiceResult.Fail("Requisição inválida.").ToApiResult();
        }

        return (await _servico.SalvarAsync(categoria)).ToApiResult();
    }

    [HttpPut("{id:int}")]
    public async Task<ApiResult> Alterar(int id, [FromBody] CategoriaModel categoria)
    {
        if (categoria is null)
        {
            return ServiceResult.Fail("Requisição inválida.").ToApiResult();
        }

        categoria.IdCategoria = id;
        return (await _servico.SalvarAsync(categoria)).ToApiResult();
    }

    [HttpDelete("{id:int}")]
    public async Task<ApiResult> Excluir(int id) =>
        (await _servico.ExcluirAsync(id)).ToApiResult();
}
