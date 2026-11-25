using PaperFlow.Models;

namespace PaperFlow.Services;

public interface IPedidoService
{
    Task<IReadOnlyList<PedidoModel>> ListarAsync();
    Task<IReadOnlyList<PedidoModel>> ListarPorClienteAsync(int clienteId);
    Task<PedidoModel> ObterAsync(int id);
    Task<ServiceResult<PedidoModel>> CriarOuObterAbertoAsync(int clienteId, DateTime? dataPrevisaoEntrega);
    Task<ServiceResult<PedidoModel>> CriarOuObterAbertoAsync(int clienteId, DateTime? dataPrevisaoEntrega, IReadOnlyList<CriarPedidoItemRequest> itens);
    Task<ServiceResult> AtualizarPrevisaoEntregaAsync(int id, DateTime? dataPrevisaoEntrega);
    Task<ServiceResult> ExcluirAsync(int id);
    Task<ServiceResult> FecharAsync(int id);
    Task<ServiceResult> EntregarAsync(int idPedido, DateTime? dataEntrega);
    Task<ServiceResult> ReabrirAsync(int idPedido, string motivo);
}
