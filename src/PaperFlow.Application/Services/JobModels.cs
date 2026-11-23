using PaperFlow.Models;

namespace PaperFlow.Services;

public sealed class JobAgendamentoInfo
{
    public int IdJobAgendado { get; init; }
    public DateTimeOffset? ProximaExecucaoUtc { get; init; }
    public DateTimeOffset? UltimaExecucaoUtc { get; init; }
    public string Estado { get; init; } = "Sem agendamento";
    public bool PossuiTrigger { get; init; }
}

public sealed class JobsAgendadosListaModel
{
    public IReadOnlyList<JobAgendadoModel> Jobs { get; init; } = new List<JobAgendadoModel>();
    public JobPainelModel Painel { get; init; } = new();
}

public sealed class JobAlternarRequest
{
    public bool Ativo { get; set; }
}

public sealed class JobPainelModel
{
    public int JobsAtivos { get; init; }
    public int ExecucoesHoje { get; init; }
    public DateTime? ProximaExecucao { get; init; }
    public int FalhasPeriodo { get; init; }
}

public sealed class RelatorioMovimentoResumo
{
    public int Pedidos { get; init; }
    public int Finalizados { get; init; }
    public int Entregues { get; init; }
    public int EmAberto { get; init; }
    public int Pacotes { get; init; }
    public double ValorTotal { get; init; }
    public double TicketMedio => Pedidos == 0 ? 0 : ValorTotal / Pedidos;
}

public sealed class RelatorioProdutoResumo
{
    public string Produto { get; init; }
    public int Quantidade { get; init; }
    public double ValorTotal { get; init; }
}

public sealed class RelatorioClienteResumo
{
    public string Cliente { get; init; }
    public int Pedidos { get; init; }
    public int Pacotes { get; init; }
    public double ValorTotal { get; init; }
    public IReadOnlyList<RelatorioProdutoResumo> Produtos { get; init; } = new List<RelatorioProdutoResumo>();
}

public sealed class RelatorioPedidoItem
{
    public int IdPedido { get; init; }
    public string Cliente { get; init; }
    public string Situacao { get; init; }
    public DateTime? DataPedido { get; init; }
    public DateTime? DataEntrega { get; init; }
    public int Pacotes { get; init; }
    public double ValorTotal { get; init; }
}

public sealed class JobExecucaoConclusao
{
    public int QuantidadePedidos { get; init; }
    public int Pacotes { get; init; }
    public double ValorTotal { get; init; }
    public bool EnviouEmail { get; init; }
    public string Resultado { get; init; }
}

public sealed class RelatorioMovimentoData
{
    public DateTime DataReferencia { get; init; }
    public DateTime Inicio { get; init; }
    public DateTime FimExclusivo { get; init; }
    public RelatorioMovimentoResumo ResumoGeral { get; init; } = new();
    public IReadOnlyList<RelatorioClienteResumo> PorCliente { get; init; } = new List<RelatorioClienteResumo>();
    public IReadOnlyList<RelatorioProdutoResumo> PorProduto { get; init; } = new List<RelatorioProdutoResumo>();
    public IReadOnlyList<RelatorioPedidoItem> Pedidos { get; init; } = new List<RelatorioPedidoItem>();
}
