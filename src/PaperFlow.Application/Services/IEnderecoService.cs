using PaperFlow.Models;

namespace PaperFlow.Services;

public interface IEnderecoService
{
    Task<IReadOnlyList<EnderecoModel>> ListarAsync(int clienteId);
    Task<ClienteModel> ObterClienteAsync(int clienteId);
    Task<EnderecoModel> ObterAsync(int clienteId, int enderecoId);
    Task<ServiceResult> SalvarAsync(int clienteId, EnderecoModel endereco);
    Task<ServiceResult> ExcluirAsync(int clienteId, int enderecoId);
    string NormalizarCep(string cep);
}
