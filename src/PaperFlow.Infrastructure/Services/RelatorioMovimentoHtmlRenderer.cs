using System.Globalization;
using System.Net;
using System.Text;

namespace PaperFlow.Services;

public sealed class RelatorioMovimentoHtmlRenderer : IRelatorioMovimentoHtmlRenderer
{
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("pt-BR");

    public string Renderizar(RelatorioMovimentoData relatorio)
    {
        var html = new StringBuilder();
        html.AppendLine("<!doctype html><html lang=\"pt-BR\"><head><meta charset=\"utf-8\">");
        html.AppendLine("<title>Relatório de movimentação de pedidos</title>");
        html.AppendLine("<style>body{font-family:Segoe UI,Arial,sans-serif;color:#1b2721;margin:0;padding:24px;background:#f6f8f7;}" +
                        ".card{background:#fff;border:1px solid #dce5df;border-radius:12px;padding:20px;margin-bottom:16px;}" +
                        "h1{font-size:22px;color:#076a34;margin:0 0 6px;}h2{font-size:16px;color:#043a1c;margin:0 0 12px;}" +
                        "p{color:#617068;margin:0 0 16px;}table{width:100%;border-collapse:collapse;font-size:13px;}" +
                        "th,td{padding:8px 10px;border-bottom:1px solid #e7f3e9;text-align:left;}" +
                        "th{background:#076a34;color:#fff;}td.num,th.num{text-align:right;}" +
                        ".kpis{display:flex;gap:12px;flex-wrap:wrap;}.kpi{flex:1;min-width:130px;background:#e7f3e9;border-radius:8px;padding:12px;}" +
                        ".kpi strong{display:block;font-size:20px;color:#076a34;}.muted{color:#617068;font-size:12px;}</style></head><body>");
        html.AppendLine("<div class=\"card\">");
        html.AppendLine("<h1>Relatório de movimentação de pedidos</h1>");
        var fimInclusivo = relatorio.FimExclusivo > DateTime.MinValue
            && relatorio.FimExclusivo.TimeOfDay == TimeSpan.Zero
            ? relatorio.FimExclusivo.AddDays(-1)
            : relatorio.FimExclusivo;
        html.AppendLine($"<p>Referência: {relatorio.DataReferencia.ToString("dd/MM/yyyy", Cultura)} " +
                        $"(período de {relatorio.Inicio.ToString("dd/MM/yyyy", Cultura)} a " +
                        $"{fimInclusivo.ToString("dd/MM/yyyy", Cultura)})</p>");
        html.AppendLine("<div class=\"kpis\">");
        html.AppendLine(Kpi("Pedidos", relatorio.ResumoGeral.Pedidos.ToString(Cultura)));
        html.AppendLine(Kpi("Finalizados", relatorio.ResumoGeral.Finalizados.ToString(Cultura)));
        html.AppendLine(Kpi("Entregues", relatorio.ResumoGeral.Entregues.ToString(Cultura)));
        html.AppendLine(Kpi("Em aberto", relatorio.ResumoGeral.EmAberto.ToString(Cultura)));
        html.AppendLine(Kpi("Pacotes", relatorio.ResumoGeral.Pacotes.ToString(Cultura)));
        html.AppendLine(Kpi("Valor total", relatorio.ResumoGeral.ValorTotal.ToString("C", Cultura)));
        html.AppendLine(Kpi("Ticket médio", relatorio.ResumoGeral.TicketMedio.ToString("C", Cultura)));
        html.AppendLine("</div></div>");

        html.AppendLine("<div class=\"card\"><h2>Totais por cliente e produto</h2>");
        if (relatorio.PorCliente.Count == 0)
        {
            html.AppendLine("<p>Não houve movimentação de pedidos no período.</p>");
        }
        else
        {
            html.AppendLine("<table><thead><tr><th>Cliente</th><th class=\"num\">Pedidos</th><th class=\"num\">Pacotes</th>" +
                            "<th class=\"num\">Valor total</th></tr></thead><tbody>");
            foreach (var cliente in relatorio.PorCliente)
            {
                html.AppendLine($"<tr><td>{Encode(cliente.Cliente)}</td><td class=\"num\">{cliente.Pedidos}</td>" +
                                $"<td class=\"num\">{cliente.Pacotes}</td>" +
                                $"<td class=\"num\">{cliente.ValorTotal.ToString("C", Cultura)}</td></tr>");
                foreach (var produto in cliente.Produtos)
                {
                    html.AppendLine($"<tr><td class=\"muted\">&nbsp;&nbsp;&nbsp;{Encode(produto.Produto)}</td>" +
                                    $"<td class=\"num\"></td><td class=\"num\">{produto.Quantidade}</td>" +
                                    $"<td class=\"num\">{produto.ValorTotal.ToString("C", Cultura)}</td></tr>");
                }
            }
            html.AppendLine("</tbody></table>");
        }
        html.AppendLine("</div>");

        html.AppendLine("<div class=\"card\"><h2>Totais por produto</h2>");
        if (relatorio.PorProduto.Count == 0)
        {
            html.AppendLine("<p>Não houve produtos movimentados no período.</p>");
        }
        else
        {
            html.AppendLine("<table><thead><tr><th>Produto</th><th class=\"num\">Quantidade</th>" +
                            "<th class=\"num\">Valor total</th></tr></thead><tbody>");
            foreach (var produto in relatorio.PorProduto)
            {
                html.AppendLine($"<tr><td>{Encode(produto.Produto)}</td><td class=\"num\">{produto.Quantidade}</td>" +
                                $"<td class=\"num\">{produto.ValorTotal.ToString("C", Cultura)}</td></tr>");
            }
            html.AppendLine("</tbody></table>");
        }
        html.AppendLine("</div>");

        html.AppendLine("<div class=\"card\"><h2>Pedidos considerados</h2>");
        if (relatorio.Pedidos.Count == 0)
        {
            html.AppendLine("<p>Nenhum pedido considerado no período.</p>");
        }
        else
        {
            html.AppendLine("<table><thead><tr><th>Pedido</th><th>Cliente</th><th>Situação</th><th>Data do pedido</th>" +
                            "<th>Data da entrega</th><th class=\"num\">Pacotes</th><th class=\"num\">Valor</th></tr></thead><tbody>");
            foreach (var pedido in relatorio.Pedidos)
            {
                html.AppendLine($"<tr><td>#{pedido.IdPedido}</td><td>{Encode(pedido.Cliente)}</td>" +
                                $"<td>{Encode(pedido.Situacao)}</td>" +
                                $"<td>{Data(pedido.DataPedido)}</td><td>{Data(pedido.DataEntrega)}</td>" +
                                $"<td class=\"num\">{pedido.Pacotes}</td>" +
                                $"<td class=\"num\">{pedido.ValorTotal.ToString("C", Cultura)}</td></tr>");
            }
            html.AppendLine("</tbody></table>");
        }
        html.AppendLine("</div>");

        html.AppendLine("<p class=\"muted\">E-mail gerado automaticamente pelo PaperFlow. Não responder.</p>");
        html.AppendLine("</body></html>");
        return html.ToString();
    }

    private static string Kpi(string rotulo, string valor) =>
        $"<div class=\"kpi\"><span>{Encode(rotulo)}</span><strong>{Encode(valor)}</strong></div>";

    private static string Data(DateTime? valor) => valor?.ToString("dd/MM/yyyy", Cultura) ?? "-";

    private static string Encode(string valor) => WebUtility.HtmlEncode(valor ?? string.Empty);
}
