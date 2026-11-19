namespace PaperFlow.Services;

public enum DashboardPeriodo
{
    SemanaAtual,
    EsteMes,
    MesAnterior,
    Ultimos3Meses,
    Ultimos6Meses,
    AnoAtual,
    Hoje,
    Personalizado
}

public enum DashboardAgrupamento
{
    Dia,
    Mes,
    Hora
}

public enum DashboardPainel
{
    EmAndamento,
    Finalizados,
    Entregues
}

public sealed class DashboardIntervalo
{
    public DateTime Inicio { get; init; }
    public DateTime FimExclusivo { get; init; }
    public DashboardAgrupamento Agrupamento { get; init; }
    public string Descricao { get; init; }
}

public sealed class DashboardPonto
{
    public string Rotulo { get; init; }
    public string Referencia { get; init; }
    public string Cliente { get; init; }
    public double Quantidade { get; init; }
    public double Pacotes { get; init; }
}

public sealed class DashboardSerie
{
    public string Titulo { get; init; }
    public IReadOnlyList<DashboardPonto> Pontos { get; init; } = new List<DashboardPonto>();
    public string ValorPropriedade { get; init; } = "Quantidade";
    public bool ExibirLegenda { get; init; } = true;
}

public sealed class DashboardIndicador
{
    public int Pedidos { get; init; }
    public int Pacotes { get; init; }
    public double ValorTotal { get; init; }
}

public sealed class DashboardData
{
    public DashboardIndicador EmAndamento { get; init; } = new();
    public DashboardIndicador Finalizados { get; init; } = new();
    public DashboardIndicador Entregues { get; init; } = new();
    public DashboardIndicador Consolidado { get; init; } = new();
    public DashboardIntervalo Intervalo { get; init; }
    public IReadOnlyList<DashboardSerie> SeriesEmAndamento { get; init; } = new List<DashboardSerie>();
    public IReadOnlyList<DashboardSerie> SerieFinalizados { get; init; } = new List<DashboardSerie>();
    public IReadOnlyList<DashboardSerie> SeriesEntregues { get; init; } = new List<DashboardSerie>();
}
