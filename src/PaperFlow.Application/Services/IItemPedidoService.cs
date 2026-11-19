using PaperFlow.Models;

namespace PaperFlow.Services;

public interface IItemPedidoService
{
    Task<IReadOnlyList<ItemPedidoModel>> ListarAsync(int pedidoId);
    Task<ItemPedidoModel> ObterAsync(int pedidoId, int produtoId);
    Task<IReadOnlyList<ProdutoModel>> ListarProdutosAsync();
    Task<ServiceResult> SalvarAsync(ItemPedidoModel item);
    Task<ServiceResult> ExcluirAsync(int pedidoId, int produtoId);
}
