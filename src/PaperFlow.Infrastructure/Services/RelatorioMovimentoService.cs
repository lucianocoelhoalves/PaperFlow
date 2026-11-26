using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;

namespace PaperFlow.Services;

public sealed class RelatorioMovimentoService : IRelatorioMovimentoService
{
    private readonly IDbContextFactory<PaperFlowContext> _factory;
    private readonly IAppClock _clock;

    public RelatorioMovimentoService(IDbContextFactory<PaperFlowContext> factory, IAppClock clock)
    {
        _factory = factory;
        _clock = clock;
    }

    public async Task<RelatorioMovimentoData> GerarAsync(DateTime dataReferencia, TimeSpan? periodo = null)
    {
        DateTime referencia;
        DateTime inicio;
        DateTime fim;

        if (periodo.HasValue && periodo.Value > TimeSpan.Zero)
        {
            referencia = PaperFlowTime.Normalize(new DateTime(
                dataReferencia.Year,
                dataReferencia.Month,
                dataReferencia.Day,
                dataReferencia.Hour,
                dataReferencia.Minute,
                0));
            fim = referencia;
            inicio = fim - periodo.Value;
        }
        else
        {
            referencia = PaperFlowTime.Normalize(dataReferencia.Date);
            inicio = referencia.AddDays(-1);
            fim = referencia;
        }

        await using var context = await _factory.CreateDbContextAsync();
        var pedidos = await context.Pedidos
            .AsNoTracking()
            .Include(pedido => pedido.Cliente)
            .Include(pedido => pedido.ItensPedido)
            .ThenInclude(item => item.Produto)
            .Where(pedido =>
                (pedido.DataPedido.HasValue && pedido.DataPedido >= inicio && pedido.DataPedido < fim)
                || (pedido.DataEntrega.HasValue && pedido.DataEntrega >= inicio && pedido.DataEntrega < fim)
                || (!pedido.DataPedido.HasValue && pedido.DataCriacao.HasValue
                    && pedido.DataCriacao >= inicio && pedido.DataCriacao < fim))
            .OrderBy(pedido => pedido.IdPedido)
            .ToListAsync();

        var itens = pedidos.SelectMany(pedido => pedido.ItensPedido).ToList();
        var valorTotal = pedidos.Sum(ValorPedido);

        var resumo = new RelatorioMovimentoResumo
        {
            Pedidos = pedidos.Count,
            Finalizados = pedidos.Count(pedido =>
                pedido.DataPedido.HasValue && pedido.DataPedido >= inicio && pedido.DataPedido < fim),
            Entregues = pedidos.Count(pedido =>
                pedido.DataEntrega.HasValue && pedido.DataEntrega >= inicio && pedido.DataEntrega < fim),
            EmAberto = pedidos.Count(pedido => !pedido.DataPedido.HasValue),
            Pacotes = itens.Sum(item => item.Quantidade),
            ValorTotal = valorTotal
        };

        var porProduto = itens
            .GroupBy(item => item.Produto?.Nome ?? $"Produto #{item.IdProduto}")
            .OrderBy(grupo => grupo.Key)
            .Select(grupo => new RelatorioProdutoResumo
            {
                Produto = grupo.Key,
                Quantidade = grupo.Sum(item => item.Quantidade),
                ValorTotal = grupo.Sum(item => item.Quantidade * item.ValorUnitario)
            })
            .ToList();

        var porCliente = pedidos
            .GroupBy(pedido => pedido.Cliente?.Nome ?? $"Cliente #{pedido.IdCliente}")
            .OrderBy(grupo => grupo.Key)
            .Select(grupo => new RelatorioClienteResumo
            {
                Cliente = grupo.Key,
                Pedidos = grupo.Count(),
                Pacotes = grupo.SelectMany(pedido => pedido.ItensPedido).Sum(item => item.Quantidade),
                ValorTotal = grupo.Sum(ValorPedido),
                Produtos = grupo
                    .SelectMany(pedido => pedido.ItensPedido)
                    .GroupBy(item => item.Produto?.Nome ?? $"Produto #{item.IdProduto}")
                    .OrderBy(item => item.Key)
                    .Select(item => new RelatorioProdutoResumo
                    {
                        Produto = item.Key,
                        Quantidade = item.Sum(produto => produto.Quantidade),
                        ValorTotal = item.Sum(produto => produto.Quantidade * produto.ValorUnitario)
                    })
                    .ToList()
            })
            .ToList();

        var detalhes = pedidos.Select(pedido => new RelatorioPedidoItem
        {
            IdPedido = pedido.IdPedido,
            Cliente = pedido.Cliente?.Nome ?? $"Cliente #{pedido.IdCliente}",
            Situacao = pedido.Situacao,
            DataPedido = pedido.DataPedido,
            DataEntrega = pedido.DataEntrega,
            Pacotes = pedido.ItensPedido.Sum(item => item.Quantidade),
            ValorTotal = ValorPedido(pedido)
        }).ToList();

        return new RelatorioMovimentoData
        {
            DataReferencia = referencia,
            Inicio = inicio,
            FimExclusivo = fim,
            ResumoGeral = resumo,
            PorCliente = porCliente,
            PorProduto = porProduto,
            Pedidos = detalhes
        };
    }

    private static double ValorPedido(PedidoModel pedido) => pedido.ValorTotal
        ?? pedido.ItensPedido.Sum(item => item.Quantidade * item.ValorUnitario);
}
