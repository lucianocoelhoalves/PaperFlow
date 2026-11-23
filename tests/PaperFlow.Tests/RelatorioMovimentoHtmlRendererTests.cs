using PaperFlow.Services;

namespace PaperFlow.Tests;

public class RelatorioMovimentoHtmlRendererTests
{
    [Fact]
    public void Renderizar_ComMovimentacao_DeveGerarTabelasEValores()
    {
        var relatorio = new RelatorioMovimentoData
        {
            DataReferencia = new DateTime(2026, 11, 23),
            Inicio = new DateTime(2026, 11, 22),
            FimExclusivo = new DateTime(2026, 11, 23),
            ResumoGeral = new RelatorioMovimentoResumo
            {
                Pedidos = 2,
                Finalizados = 1,
                Entregues = 1,
                EmAberto = 0,
                Pacotes = 5,
                ValorTotal = 100.5
            },
            PorCliente = new List<RelatorioClienteResumo>
            {
                new()
                {
                    Cliente = "Cliente <A>",
                    Pedidos = 2,
                    Pacotes = 5,
                    ValorTotal = 100.5,
                    Produtos = new List<RelatorioProdutoResumo>
                    {
                        new() { Produto = "Papel A", Quantidade = 5, ValorTotal = 100.5 }
                    }
                }
            },
            PorProduto = new List<RelatorioProdutoResumo>
            {
                new() { Produto = "Papel A", Quantidade = 5, ValorTotal = 100.5 }
            },
            Pedidos = new List<RelatorioPedidoItem>
            {
                new()
                {
                    IdPedido = 10,
                    Cliente = "Cliente <A>",
                    Situacao = "Entregue",
                    DataEntrega = new DateTime(2026, 11, 22),
                    Pacotes = 5,
                    ValorTotal = 100.5
                }
            }
        };

        var html = new RelatorioMovimentoHtmlRenderer().Renderizar(relatorio);

        Assert.Contains("Relatório de movimentação de pedidos", html);
        Assert.Contains("Cliente &lt;A&gt;", html);
        Assert.Contains("Totais por cliente e produto", html);
        Assert.Contains("Totais por produto", html);
        Assert.Contains("Pedidos considerados", html);
        Assert.Contains("100,50", html);
    }

    [Fact]
    public void Renderizar_SemMovimentacao_DeveExibirMensagensDePeriodoVazio()
    {
        var html = new RelatorioMovimentoHtmlRenderer().Renderizar(new RelatorioMovimentoData
        {
            DataReferencia = new DateTime(2026, 11, 23)
        });

        Assert.Contains("Não houve movimentação de pedidos no período.", html);
        Assert.Contains("Não houve produtos movimentados no período.", html);
        Assert.Contains("Nenhum pedido considerado no período.", html);
    }
}
