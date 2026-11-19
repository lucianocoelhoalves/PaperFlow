using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Validators;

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

public sealed class EnderecoService : IEnderecoService
{
    private readonly IDbContextFactory<PaperFlowContext> _factory;
    private readonly EnderecoValidator _validator;

    public EnderecoService(IDbContextFactory<PaperFlowContext> factory, EnderecoValidator validator)
    {
        _factory = factory;
        _validator = validator;
    }

    public async Task<IReadOnlyList<EnderecoModel>> ListarAsync(int clienteId)
    {
        await using var context = await _factory.CreateDbContextAsync();
        var cliente = await context.Clientes
            .AsNoTracking()
            .Include(item => item.Enderecos)
            .FirstOrDefaultAsync(item => item.IdUsuario == clienteId);

        return cliente?.Enderecos.OrderBy(item => item.IdEndereco).ToList() ?? new List<EnderecoModel>();
    }

    public async Task<ClienteModel> ObterClienteAsync(int clienteId)
    {
        await using var context = await _factory.CreateDbContextAsync();
        return await context.Clientes.AsNoTracking().FirstOrDefaultAsync(item => item.IdUsuario == clienteId);
    }

    public async Task<EnderecoModel> ObterAsync(int clienteId, int enderecoId)
    {
        var enderecos = await ListarAsync(clienteId);
        return enderecos.FirstOrDefault(item => item.IdEndereco == enderecoId);
    }

    public string NormalizarCep(string cep)
    {
        var digitos = new string((cep ?? string.Empty).Where(char.IsDigit).ToArray());
        return digitos.Length == 8 ? digitos.Insert(5, "-") : cep;
    }

    public async Task<ServiceResult> SalvarAsync(int clienteId, EnderecoModel endereco)
    {
        endereco.CEP = NormalizarCep(endereco.CEP);
        endereco.Estado = endereco.Estado?.Trim().ToUpperInvariant();

        var erros = _validator.Validate(endereco);
        if (erros.HasErrors)
        {
            return ServiceResult.Fail("Revise os campos destacados.", erros.ToDictionary());
        }

        await using var context = await _factory.CreateDbContextAsync();
        var cliente = await context.Clientes
            .Include(item => item.Enderecos)
            .FirstOrDefaultAsync(item => item.IdUsuario == clienteId);

        if (cliente == null)
        {
            return ServiceResult.Fail("Cliente não encontrado.");
        }

        var inclusao = endereco.IdEndereco == 0;

        if (inclusao)
        {
            endereco.IdEndereco = cliente.Enderecos.Count == 0
                ? 1
                : cliente.Enderecos.Max(item => item.IdEndereco) + 1;

            if (cliente.Enderecos.Count == 0)
            {
                endereco.Selecionado = true;
            }

            cliente.Enderecos.Add(endereco);
        }
        else
        {
            var atual = cliente.Enderecos.FirstOrDefault(item => item.IdEndereco == endereco.IdEndereco);
            if (atual == null)
            {
                return ServiceResult.Fail("Endereço não encontrado.");
            }

            context.Entry(atual).CurrentValues.SetValues(endereco);
            if (context.Entry(atual).State == EntityState.Unchanged)
            {
                return ServiceResult.Ok("Nenhum dado do endereço foi alterado.");
            }
        }

        if (endereco.Selecionado)
        {
            foreach (var outro in cliente.Enderecos.Where(item => item.IdEndereco != endereco.IdEndereco))
            {
                outro.Selecionado = false;
            }
        }

        try
        {
            await context.SaveChangesAsync();
            return ServiceResult.Ok(inclusao
                ? "Endereço cadastrado com sucesso."
                : "Endereço alterado com sucesso.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail("Não foi possível salvar o endereço.");
        }
    }

    public async Task<ServiceResult> ExcluirAsync(int clienteId, int enderecoId)
    {
        await using var context = await _factory.CreateDbContextAsync();
        var cliente = await context.Clientes
            .Include(item => item.Enderecos)
            .FirstOrDefaultAsync(item => item.IdUsuario == clienteId);

        if (cliente == null)
        {
            return ServiceResult.Fail("Cliente não encontrado.");
        }

        var endereco = cliente.Enderecos.FirstOrDefault(item => item.IdEndereco == enderecoId);
        if (endereco == null)
        {
            return ServiceResult.Fail("Endereço não encontrado.");
        }

        cliente.Enderecos.Remove(endereco);

        if (endereco.Selecionado && cliente.Enderecos.Any())
        {
            cliente.Enderecos.OrderBy(item => item.IdEndereco).First().Selecionado = true;
        }

        try
        {
            await context.SaveChangesAsync();
            return ServiceResult.Ok("Endereço excluído com sucesso.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail("Não foi possível excluir o endereço.");
        }
    }
}
