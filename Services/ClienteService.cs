using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Validators;

namespace PaperFlow.Services;

public interface IClienteService
{
    Task<IReadOnlyList<ClienteModel>> ListarAsync();
    Task<ClienteModel> ObterAsync(int id);
    Task<ServiceResult> SalvarAsync(ClienteModel cliente, bool inclusao);
    Task<ServiceResult> ExcluirAsync(int id);
}

public sealed class ClienteService : IClienteService
{
    private readonly IDbContextFactory<PaperFlowContext> _factory;
    private readonly ClienteValidator _validator;

    public ClienteService(IDbContextFactory<PaperFlowContext> factory, ClienteValidator validator)
    {
        _factory = factory;
        _validator = validator;
    }

    public async Task<IReadOnlyList<ClienteModel>> ListarAsync()
    {
        await using var context = await _factory.CreateDbContextAsync();
        return await context.Clientes
            .AsNoTracking()
            .OrderBy(cliente => cliente.Nome)
            .Select(cliente => new ClienteModel
            {
                IdUsuario = cliente.IdUsuario,
                Nome = cliente.Nome,
                PodeExcluir = !cliente.Pedidos.Any() && !cliente.Enderecos.Any()
            })
            .ToListAsync();
    }

    public async Task<ClienteModel> ObterAsync(int id)
    {
        await using var context = await _factory.CreateDbContextAsync();
        return await context.Clientes.AsNoTracking().FirstOrDefaultAsync(item => item.IdUsuario == id);
    }

    public async Task<ServiceResult> SalvarAsync(ClienteModel cliente, bool inclusao)
    {
        var erros = _validator.Validate(cliente, inclusao);
        if (erros.HasErrors)
        {
            return ServiceResult.Fail("Revise os campos destacados.", erros.ToDictionary());
        }

        await using var context = await _factory.CreateDbContextAsync();

        try
        {
            var nome = cliente.Nome.Trim();

            if (inclusao)
            {
                context.Clientes.Add(new ClienteModel
                {
                    Nome = nome,
                    Email = string.Empty,
                    CPF = string.Empty,
                    DataNascimento = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Unspecified)
                });
            }
            else
            {
                var atual = await context.Clientes.FindAsync(cliente.IdUsuario);
                if (atual == null)
                {
                    return ServiceResult.Fail("Cliente não encontrado.");
                }

                atual.Nome = nome;
            }

            await context.SaveChangesAsync();
            return ServiceResult.Ok(inclusao
                ? "Cliente cadastrado com sucesso."
                : "Cliente alterado com sucesso.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail("Não foi possível salvar o cliente.");
        }
    }

    public async Task<ServiceResult> ExcluirAsync(int id)
    {
        await using var context = await _factory.CreateDbContextAsync();
        var cliente = await context.Clientes
            .Include(item => item.Pedidos)
            .Include(item => item.Enderecos)
            .FirstOrDefaultAsync(item => item.IdUsuario == id);

        if (cliente == null)
        {
            return ServiceResult.Fail("Cliente não encontrado.");
        }

        if (cliente.Pedidos.Any() || cliente.Enderecos.Any())
        {
            return ServiceResult.Fail("Não é possível excluir o cliente: existem pedidos ou endereços vinculados.");
        }

        try
        {
            context.Clientes.Remove(cliente);
            await context.SaveChangesAsync();
            return ServiceResult.Ok("Cliente excluído com sucesso.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult.Fail("Não foi possível excluir o cliente.");
        }
    }
}
