using System.Globalization;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Services.Enums;

namespace PaperFlow.Services;

public sealed class DashboardService : IDashboardService
{
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("pt-BR");
    private readonly IDbContextFactory<PaperFlowContext> _factory;

    public DashboardService(IDbContextFactory<PaperFlowContext> factory)
    {
        _factory = factory;
    }

    private static DateTime InicioSemana(DateTime data)
    {
        var diferenca = (7 + (data.DayOfWeek - DayOfWeek.Monday)) % 7;
        return data.AddDays(-diferenca).Date;
    }

    public DashboardIntervalo ObterIntervalo(
        DashboardPeriodo periodo,
        DateTime? dataInicial = null,
        DateTime? dataFinal = null) => CriarIntervalo(periodo, dataInicial, dataFinal);

    private static DashboardIntervalo CriarIntervalo(
        DashboardPeriodo periodo,
        DateTime? dataInicial,
        DateTime? dataFinal)
    {
        var hoje = PaperFlowTime.Now.Date;
        var primeiroDiaMes = new DateTime(hoje.Year, hoje.Month, 1);
        var inicioSemana = InicioSemana(hoje);
        var fimMes = primeiroDiaMes.AddMonths(1);
        var fimAno = new DateTime(hoje.Year + 1, 1, 1);

        return periodo switch
        {
            DashboardPeriodo.SemanaAtual => new DashboardIntervalo
            {
                Inicio = inicioSemana,
                FimExclusivo = inicioSemana.AddDays(7),
                Agrupamento = DashboardAgrupamento.Dia,
                Descricao = $"Semana atual ({inicioSemana:dd/MM} a {inicioSemana.AddDays(6):dd/MM})"
            },
            DashboardPeriodo.EsteMes => new DashboardIntervalo
            {
                Inicio = primeiroDiaMes,
                FimExclusivo = fimMes,
                Agrupamento = DashboardAgrupamento.Dia,
                Descricao = $"Este mês ({Cultura.DateTimeFormat.GetMonthName(hoje.Month)} de {hoje.Year})"
            },
            DashboardPeriodo.MesAnterior => new DashboardIntervalo
            {
                Inicio = primeiroDiaMes.AddMonths(-1),
                FimExclusivo = primeiroDiaMes,
                Agrupamento = DashboardAgrupamento.Dia,
                Descricao = $"Mês anterior ({primeiroDiaMes.AddMonths(-1):MM/yyyy})"
            },
            DashboardPeriodo.Ultimos3Meses => new DashboardIntervalo
            {
                Inicio = primeiroDiaMes.AddMonths(-2),
                FimExclusivo = fimMes,
                Agrupamento = DashboardAgrupamento.Mes,
                Descricao = "Últimos 3 meses"
            },
            DashboardPeriodo.Ultimos6Meses => new DashboardIntervalo
            {
                Inicio = primeiroDiaMes.AddMonths(-5),
                FimExclusivo = fimMes,
                Agrupamento = DashboardAgrupamento.Mes,
                Descricao = "Últimos 6 meses (semestre)"
            },
            DashboardPeriodo.AnoAtual => new DashboardIntervalo
            {
                Inicio = new DateTime(hoje.Year, 1, 1),
                FimExclusivo = fimAno,
                Agrupamento = DashboardAgrupamento.Mes,
                Descricao = $"Ano atual ({hoje.Year})"
            },
            DashboardPeriodo.Hoje => new DashboardIntervalo
            {
                Inicio = hoje,
                FimExclusivo = hoje.AddDays(1),
                Agrupamento = DashboardAgrupamento.Hora,
                Descricao = $"Hoje ({hoje:dd/MM})"
            },
            DashboardPeriodo.Personalizado => CriarIntervaloPersonalizado(dataInicial, dataFinal),
            _ => throw new ArgumentOutOfRangeException(nameof(periodo))
        };
    }

    private static DashboardIntervalo CriarIntervaloPersonalizado(DateTime? dataInicial, DateTime? dataFinal)
    {
        if (!dataInicial.HasValue)
        {
            throw new ArgumentException("Informe a data inicial do período personalizado.", nameof(dataInicial));
        }

        if (!dataFinal.HasValue)
        {
            throw new ArgumentException("Informe a data final do período personalizado.", nameof(dataFinal));
        }

        var inicio = dataInicial.Value.Date;
        var fim = dataFinal.Value.Date;
        if (inicio > fim)
        {
            throw new ArgumentException("A data inicial não pode ser maior que a data final.", nameof(dataInicial));
        }

        var formato = inicio.Year == fim.Year ? "dd/MM" : "dd/MM/yyyy";
        return new DashboardIntervalo
        {
            Inicio = inicio,
            FimExclusivo = fim.AddDays(1),
            Agrupamento = DashboardAgrupamento.Dia,
            Descricao = $"Período personalizado ({inicio.ToString(formato, Cultura)} a {fim.ToString(formato, Cultura)})"
        };
    }

    private static Expression<Func<PedidoModel, bool>> CriarFiltro(
        DashboardPainel painel,
        DashboardPeriodo periodo,
        DateTime inicio,
        DateTime fim,
        DateTime hoje)
    {
        if (periodo == DashboardPeriodo.Hoje)
        {
            return painel switch
            {
                DashboardPainel.Finalizados => pedido =>
                    pedido.DataPedido >= hoje
                    && !pedido.DataEntrega.HasValue,
                DashboardPainel.Entregues => pedido =>
                    pedido.DataEntrega >= hoje,
                _ => pedido => !pedido.DataPedido.HasValue
                    && !pedido.DataEntrega.HasValue
            };
        }

        return painel switch
        {
            DashboardPainel.Finalizados => pedido =>
                pedido.DataPedido.HasValue
                && pedido.DataPedido >= inicio
                && pedido.DataPedido < fim
                && !pedido.DataEntrega.HasValue,
            DashboardPainel.Entregues => pedido =>
                pedido.DataPedido.HasValue
                && pedido.DataEntrega.HasValue
                && pedido.DataEntrega >= inicio
                && pedido.DataEntrega < fim,
            _ => pedido =>
                (pedido.DataCriacao ?? pedido.DataPedido ?? pedido.DataEntrega) >= inicio
                && (pedido.DataCriacao ?? pedido.DataPedido ?? pedido.DataEntrega) < fim
                && !pedido.DataPedido.HasValue
                && !pedido.DataEntrega.HasValue
        };
    }

    private static DateTime ObterDataGrafico(
        PedidoGraficoItem pedido,
        DashboardPainel painel,
        DashboardPeriodo periodo,
        DateTime hoje)
    {
        var data = pedido.DataReferencia(painel);
        if (periodo != DashboardPeriodo.Hoje || painel == DashboardPainel.Entregues)
        {
            return data;
        }

        return hoje.AddHours(data.Hour);
    }

    public async Task<DashboardData> ObterAsync(
        DashboardPeriodo periodo,
        DateTime? dataInicial = null,
        DateTime? dataFinal = null)
    {
        var intervalo = ObterIntervalo(periodo, dataInicial, dataFinal);
        var inicio = PaperFlowTime.Normalize(intervalo.Inicio);
        var fim = PaperFlowTime.Normalize(intervalo.FimExclusivo);
        var hoje = PaperFlowTime.Now.Date;

        var filtroEmAndamento = CriarFiltro(DashboardPainel.EmAndamento, periodo, inicio, fim, hoje);
        var filtroFinalizados = CriarFiltro(DashboardPainel.Finalizados, periodo, inicio, fim, hoje);
        var filtroEntregues = CriarFiltro(DashboardPainel.Entregues, periodo, inicio, fim, hoje);

        Func<PedidoGraficoItem, DateTime> dataEmAndamento = pedido =>
            ObterDataGrafico(pedido, DashboardPainel.EmAndamento, periodo, hoje);
        Func<PedidoGraficoItem, DateTime> dataFinalizados = pedido =>
            ObterDataGrafico(pedido, DashboardPainel.Finalizados, periodo, hoje);
        Func<PedidoGraficoItem, DateTime> dataEntregues = pedido =>
            ObterDataGrafico(pedido, DashboardPainel.Entregues, periodo, hoje);

        Expression<Func<PedidoModel, PedidoGraficoItem>> projetarPedido = pedido => new PedidoGraficoItem
        {
            IdPedido = pedido.IdPedido,
            DataCriacao = pedido.DataCriacao,
            DataPedido = pedido.DataPedido,
            DataEntrega = pedido.DataEntrega,
            Cliente = pedido.Cliente.Nome,
            Pacotes = pedido.ItensPedido.Sum(item => (int?)item.Quantidade) ?? 0,
            Valor = pedido.ValorTotal ?? 0
        };

        await using var context = await _factory.CreateDbContextAsync();

        var emAndamentoPedidos = await context.Pedidos
            .AsNoTracking()
            .Where(filtroEmAndamento)
            .Select(projetarPedido)
            .ToListAsync();

        var finalizadosPedidos = await context.Pedidos
            .AsNoTracking()
            .Where(filtroFinalizados)
            .Select(projetarPedido)
            .ToListAsync();

        var entreguesPedidos = await context.Pedidos
            .AsNoTracking()
            .Where(filtroEntregues)
            .Select(projetarPedido)
            .ToListAsync();

        return new DashboardData
        {
            EmAndamento = CriarIndicador(emAndamentoPedidos),
            Finalizados = CriarIndicador(finalizadosPedidos),
            Entregues = CriarIndicador(entreguesPedidos),
            Consolidado = CriarIndicador(emAndamentoPedidos
                .Concat(finalizadosPedidos)
                .Concat(entreguesPedidos)
                .GroupBy(pedido => pedido.IdPedido)
                .Select(grupo => grupo.First())),
            Intervalo = intervalo,
            SeriesEmAndamento = MontarSeriesGrafico(
                emAndamentoPedidos, intervalo, periodo, DashboardPainel.EmAndamento, hoje, dataEmAndamento),
            SerieFinalizados = MontarSeriesFinalizados(finalizadosPedidos, intervalo, periodo, hoje, dataFinalizados),
            SeriesEntregues = MontarSeriesGrafico(
                entreguesPedidos, intervalo, periodo, DashboardPainel.Entregues, hoje, dataEntregues)
        };
    }

    private static DashboardIndicador CriarIndicador(IEnumerable<PedidoGraficoItem> pedidos)
    {
        var lista = pedidos as ICollection<PedidoGraficoItem> ?? pedidos.ToList();
        return new DashboardIndicador
        {
            Pedidos = lista.Count,
            Pacotes = lista.Sum(p => p.Pacotes),
            ValorTotal = lista.Sum(p => p.Valor)
        };
    }

    private IReadOnlyList<DashboardSerie> MontarSeriesFinalizados(
        IReadOnlyList<PedidoGraficoItem> pedidos,
        DashboardIntervalo intervalo,
        DashboardPeriodo periodo,
        DateTime hoje,
        Func<PedidoGraficoItem, DateTime> obterData) => MontarSeriesGrafico(
            pedidos,
            intervalo,
            periodo,
            DashboardPainel.Finalizados,
            hoje,
            obterData,
            intervalo.Agrupamento,
            "Quantidade");

    private List<DashboardBucket> CriarBucketsGrafico(
        DashboardIntervalo intervalo,
        DashboardPeriodo periodo,
        DashboardAgrupamento agrupamento)
    {
        var buckets = CriarBuckets(intervalo.Inicio, intervalo.FimExclusivo, agrupamento);
        if (periodo == DashboardPeriodo.EsteMes && agrupamento == DashboardAgrupamento.Dia)
        {
            return buckets
                .Select(bucket => bucket with { Rotulo = bucket.Chave.Day.ToString("00", Cultura) })
                .ToList();
        }

        return buckets;
    }

    private static List<DashboardBucket> CriarBucketsEmAndamentoHoje(
        DateTime hoje,
        IReadOnlyList<PedidoGraficoItem> pedidos,
        Func<PedidoGraficoItem, DateTime> obterData)
    {
        const int horaInicial = 8;
        const int horaFinal = 20;

        var buckets = new List<DashboardBucket>();
        for (var hora = horaInicial; hora <= horaFinal; hora++)
        {
            var chave = hoje.AddHours(hora);
            buckets.Add(CriarBucketHora(chave));
        }

        var chaves = buckets.Select(bucket => bucket.Chave).ToHashSet();
        foreach (var pedido in pedidos)
        {
            var chave = ObterChaveBucket(obterData(pedido), DashboardAgrupamento.Hora);
            if ((chave.Hour < horaInicial || chave.Hour > horaFinal) && chaves.Add(chave))
            {
                buckets.Add(CriarBucketHora(chave));
            }
        }

        return buckets.OrderBy(bucket => bucket.Chave).ToList();
    }

    private static DashboardBucket CriarBucketHora(DateTime data) =>
        new(data, data.ToString("HH:mm", Cultura), data.ToString("dd/MM/yyyy HH:mm", Cultura));

    private IReadOnlyList<DashboardSerie> MontarSeriesGrafico(
        IReadOnlyList<PedidoGraficoItem> pedidos,
        DashboardIntervalo intervalo,
        DashboardPeriodo periodo,
        DashboardPainel painel,
        DateTime hoje,
        Func<PedidoGraficoItem, DateTime> obterData,
        DashboardAgrupamento? agrupamento = null,
        string valorPropriedade = "Pacotes")
    {
        if (pedidos.Count == 0)
        {
            return Array.Empty<DashboardSerie>();
        }

        var agrupamentoGrafico = agrupamento ?? ObterAgrupamentoGrafico(periodo, painel);
        if (agrupamentoGrafico == DashboardAgrupamento.Mes)
        {
            return MontarSerieMensal(pedidos, intervalo, periodo, hoje, obterData, valorPropriedade);
        }

        var buckets = CriarBucketsGrafico(intervalo, periodo, agrupamentoGrafico);
        if (periodo == DashboardPeriodo.Hoje)
        {
            if (painel == DashboardPainel.EmAndamento && agrupamentoGrafico == DashboardAgrupamento.Hora)
            {
                buckets = CriarBucketsEmAndamentoHoje(intervalo.Inicio, pedidos, obterData);
            }
            else if (painel == DashboardPainel.Entregues)
            {
                var ultimaEntrega = pedidos
                    .Select(pedido => obterData(pedido).Date)
                    .DefaultIfEmpty(intervalo.Inicio.Date)
                    .Max();
                var fimGrafico = ultimaEntrega.AddDays(1);
                if (fimGrafico > intervalo.FimExclusivo)
                {
                    buckets = CriarBuckets(intervalo.Inicio, fimGrafico, DashboardAgrupamento.Dia);
                }
            }
        }

        return MontarSeriesPorCliente(
            pedidos, buckets, agrupamentoGrafico, obterData, valorPropriedade);
    }

    private static DashboardAgrupamento ObterAgrupamentoGrafico(DashboardPeriodo periodo, DashboardPainel painel)
    {
        if (periodo == DashboardPeriodo.Hoje)
        {
            return painel == DashboardPainel.EmAndamento
                ? DashboardAgrupamento.Hora
                : DashboardAgrupamento.Dia;
        }

        return periodo switch
        {
            DashboardPeriodo.Ultimos3Meses => DashboardAgrupamento.Mes,
            DashboardPeriodo.Ultimos6Meses => DashboardAgrupamento.Mes,
            DashboardPeriodo.AnoAtual => DashboardAgrupamento.Mes,
            _ => DashboardAgrupamento.Dia
        };
    }

    private IReadOnlyList<DashboardSerie> MontarSerieMensal(
        IReadOnlyList<PedidoGraficoItem> pedidos,
        DashboardIntervalo intervalo,
        DashboardPeriodo periodo,
        DateTime hoje,
        Func<PedidoGraficoItem, DateTime> obterData,
        string valorPropriedade = "Pacotes")
    {
        var buckets = CriarBuckets(intervalo.Inicio, intervalo.FimExclusivo, DashboardAgrupamento.Mes);
        var porBucket = new Dictionary<DateTime, (int pedidos, int pacotes)>();

        foreach (var pedido in pedidos)
        {
            var chave = ObterChaveBucket(obterData(pedido), DashboardAgrupamento.Mes);
            var atual = porBucket.GetValueOrDefault(chave);
            porBucket[chave] = (atual.pedidos + 1, atual.pacotes + pedido.Pacotes);
        }

        if (periodo == DashboardPeriodo.AnoAtual)
        {
            buckets = buckets
                .Where(bucket => bucket.Chave.Month <= hoje.Month || porBucket.ContainsKey(bucket.Chave))
                .ToList();
        }

        var pontos = buckets.Select(bucket =>
        {
            var valor = porBucket.GetValueOrDefault(bucket.Chave);
            return new DashboardPonto
            {
                Rotulo = bucket.Rotulo,
                Referencia = bucket.Referencia,
                Quantidade = valor.pedidos,
                Pacotes = valor.pacotes
            };
        }).ToList();

        return new[]
        {
            new DashboardSerie
            {
                Titulo = "Pedidos",
                Pontos = pontos,
                ValorPropriedade = valorPropriedade
            }
        };
    }

    private IReadOnlyList<DashboardSerie> MontarSeriesPorCliente(
        IReadOnlyList<PedidoGraficoItem> pedidos,
        IReadOnlyList<DashboardBucket> buckets,
        DashboardAgrupamento agrupamento,
        Func<PedidoGraficoItem, DateTime> obterData,
        string valorPropriedade = "Pacotes")
    {
        return pedidos
            .GroupBy(pedido => pedido.Cliente ?? $"Pedido #{pedido.IdPedido}")
            .OrderBy(grupo => grupo.Key)
            .Select(grupo =>
            {
                var porBucket = new Dictionary<DateTime, (int pedidos, int pacotes)>();
                foreach (var pedido in grupo)
                {
                    var chave = ObterChaveBucket(obterData(pedido), agrupamento);
                    var atual = porBucket.GetValueOrDefault(chave);
                    porBucket[chave] = (atual.pedidos + 1, atual.pacotes + pedido.Pacotes);
                }

                return new DashboardSerie
                {
                    Titulo = grupo.Key,
                    ValorPropriedade = valorPropriedade,
                    Pontos = buckets.Select(bucket =>
                    {
                        var valor = porBucket.GetValueOrDefault(bucket.Chave);
                        return new DashboardPonto
                        {
                            Rotulo = bucket.Rotulo,
                            Referencia = bucket.Referencia,
                            Cliente = grupo.Key,
                            Quantidade = valor.pedidos,
                            Pacotes = valor.pacotes
                        };
                    }).ToList()
                };
            })
            .ToList();
    }

    private List<DashboardBucket> CriarBuckets(DateTime inicio, DateTime fimExclusivo, DashboardAgrupamento agrupamento)
    {
        var buckets = new List<DashboardBucket>();

        if (agrupamento == DashboardAgrupamento.Dia)
        {
            var atual = inicio.Date;
            var ultimo = fimExclusivo.Date.AddDays(-1);
            while (atual <= ultimo)
            {
                buckets.Add(new DashboardBucket(
                    atual,
                    atual.ToString("dd/MM", Cultura),
                    atual.ToString("dd/MM/yyyy", Cultura)));
                atual = atual.AddDays(1);
            }

            return buckets;
        }

        if (agrupamento == DashboardAgrupamento.Mes)
        {
            var atual = new DateTime(inicio.Year, inicio.Month, 1);
            var limite = new DateTime(fimExclusivo.Year, fimExclusivo.Month, 1);
            while (atual < limite)
            {
                var nomeMes = Cultura.TextInfo.ToTitleCase(Cultura.DateTimeFormat.GetMonthName(atual.Month));
                var mesAbreviado = Cultura.TextInfo.ToTitleCase(Cultura.DateTimeFormat.GetAbbreviatedMonthName(atual.Month));
                buckets.Add(new DashboardBucket(
                    atual,
                    $"{mesAbreviado}/{atual.Year % 100:00}",
                    $"{nomeMes}/{atual.Year}"));
                atual = atual.AddMonths(1);
            }

            return buckets;
        }

        var horario = inicio;
        while (horario < fimExclusivo)
        {
            buckets.Add(new DashboardBucket(
                horario,
                horario.ToString("HH:mm", Cultura),
                horario.ToString("dd/MM/yyyy HH:mm", Cultura)));
            horario = horario.AddHours(1);
        }

        return buckets;
    }

    private static DateTime ObterChaveBucket(DateTime data, DashboardAgrupamento agrupamento) => agrupamento switch
    {
        DashboardAgrupamento.Dia => data.Date,
        DashboardAgrupamento.Mes => new DateTime(data.Year, data.Month, 1),
        _ => new DateTime(data.Year, data.Month, data.Day, data.Hour, 0, 0)
    };

    private sealed class PedidoGraficoItem
    {
        public int IdPedido { get; init; }
        public DateTime? DataCriacao { get; init; }
        public DateTime? DataPedido { get; init; }
        public DateTime? DataEntrega { get; init; }
        public string Cliente { get; init; }
        public int Pacotes { get; init; }
        public double Valor { get; init; }

        public DateTime DataReferencia(DashboardPainel painel) => painel switch
        {
            DashboardPainel.Finalizados => DataPedido ?? DataCriacao ?? DataEntrega ?? default,
            DashboardPainel.Entregues => DataEntrega ?? default,
            _ => DataCriacao ?? DataPedido ?? DataEntrega ?? default
        };
    }

    private sealed record DashboardBucket(DateTime Chave, string Rotulo, string Referencia);
}
