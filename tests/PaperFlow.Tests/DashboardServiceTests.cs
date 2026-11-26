using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;

namespace PaperFlow.Tests;

public class DashboardServiceTests : IAsyncLifetime
{
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("pt-BR");

    private SqliteTestDatabase _database = null!;
    private DashboardService _service = null!;
    private TestAppClock _clock = null!;

    public Task InitializeAsync()
    {
        _database = new SqliteTestDatabase();
        _clock = new TestAppClock();
        _service = new DashboardService(_database.Factory, _clock);
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _database.DisposeAsync().AsTask();

    private DateTime Hoje => _clock.Now.Date;

    private static string NomeMes(int mes) => Cultura.TextInfo.ToTitleCase(Cultura.DateTimeFormat.GetMonthName(mes));

    private static string NomeMesAbreviado(int mes) =>
        Cultura.TextInfo.ToTitleCase(Cultura.DateTimeFormat.GetAbbreviatedMonthName(mes));

    private static string RotuloMes(DateTime data) => $"{NomeMesAbreviado(data.Month)}/{data.Year % 100:00}";

    private static string ReferenciaMes(DateTime data) => $"{NomeMes(data.Month)}/{data.Year}";

    private static IReadOnlyList<string> RotulosBucketsDia(DateTime inicio, DateTime fimExclusivo)
    {
        var rotulos = new List<string>();
        for (var atual = inicio.Date; atual < fimExclusivo.Date; atual = atual.AddDays(1))
        {
            rotulos.Add(atual.ToString("dd/MM", Cultura));
        }

        return rotulos;
    }

    private static IReadOnlyList<string> RotulosBucketsMes(DateTime inicio, DateTime fimExclusivo)
    {
        var rotulos = new List<string>();
        var atual = new DateTime(inicio.Year, inicio.Month, 1);
        var limite = new DateTime(fimExclusivo.Year, fimExclusivo.Month, 1);
        while (atual < limite)
        {
            rotulos.Add(RotuloMes(atual));
            atual = atual.AddMonths(1);
        }

        return rotulos;
    }

    private static ClienteModel NovoCliente(string nome) =>
        new()
        {
            Nome = nome,
            Email = $"{nome.ToLowerInvariant()}@teste.com",
            Senha = "senha-teste",
            CPF = "12345678901234"
        };

    private async Task<int> SeedClienteAsync(string nome)
    {
        var cliente = NovoCliente(nome);
        await _database.SeedAsync(cliente);
        return cliente.IdUsuario;
    }

    private async Task<int> SeedCategoriaAsync()
    {
        var categoria = new CategoriaModel { Nome = "Categoria" };
        await _database.SeedAsync(categoria);
        return categoria.IdCategoria;
    }

    private async Task<int> SeedProdutoAsync(int idCategoria)
    {
        var produto = new ProdutoModel
        {
            Nome = "Produto",
            IdCategoria = idCategoria,
            Preco = 10,
            Estoque = 100
        };
        await _database.SeedAsync(produto);
        return produto.IdProduto;
    }

    private async Task<int> SeedPedidoAsync(
        int clienteId,
        DateTime? dataCriacao = null,
        DateTime? dataPedido = null,
        DateTime? dataEntrega = null,
        double valorTotal = 0)
    {
        var pedido = new PedidoModel
        {
            IdCliente = clienteId,
            DataCriacao = dataCriacao,
            DataPedido = dataPedido,
            DataEntrega = dataEntrega,
            ValorTotal = valorTotal
        };
        await _database.SeedAsync(pedido);
        return pedido.IdPedido;
    }

    private async Task SeedItemAsync(int pedidoId, int produtoId, int quantidade) =>
        await _database.SeedAsync(new ItemPedidoModel
        {
            IdPedido = pedidoId,
            IdProduto = produtoId,
            Quantidade = quantidade,
            ValorUnitario = 10
        });

    [Fact]
    public void ObterIntervalo_TodosOsPeriodos_DeveRetornarIntervalosEsperados()
    {
        var hoje = Hoje;
        var primeiroDiaMes = new DateTime(hoje.Year, hoje.Month, 1);
        var inicioSemana = hoje.AddDays(-((7 + (hoje.DayOfWeek - DayOfWeek.Monday)) % 7)).Date;

        var esperados = new (DashboardPeriodo Periodo, DateTime Inicio, DateTime Fim, DashboardAgrupamento Agrupamento, string Descricao)[]
        {
            (DashboardPeriodo.SemanaAtual, inicioSemana, inicioSemana.AddDays(7), DashboardAgrupamento.Dia,
                $"Semana atual ({inicioSemana:dd/MM} a {inicioSemana.AddDays(6):dd/MM})"),
            (DashboardPeriodo.EsteMes, primeiroDiaMes, primeiroDiaMes.AddMonths(1), DashboardAgrupamento.Dia,
                $"Este mês ({Cultura.DateTimeFormat.GetMonthName(hoje.Month)} de {hoje.Year})"),
            (DashboardPeriodo.MesAnterior, primeiroDiaMes.AddMonths(-1), primeiroDiaMes, DashboardAgrupamento.Dia,
                $"Mês anterior ({primeiroDiaMes.AddMonths(-1):MM/yyyy})"),
            (DashboardPeriodo.Ultimos3Meses, primeiroDiaMes.AddMonths(-2), primeiroDiaMes.AddMonths(1),
                DashboardAgrupamento.Mes, "Últimos 3 meses"),
            (DashboardPeriodo.Ultimos6Meses, primeiroDiaMes.AddMonths(-5), primeiroDiaMes.AddMonths(1),
                DashboardAgrupamento.Mes, "Últimos 6 meses (semestre)"),
            (DashboardPeriodo.AnoAtual, new DateTime(hoje.Year, 1, 1), new DateTime(hoje.Year + 1, 1, 1),
                DashboardAgrupamento.Mes, $"Ano atual ({hoje.Year})"),
            (DashboardPeriodo.Hoje, hoje, hoje.AddDays(1), DashboardAgrupamento.Hora, $"Hoje ({hoje:dd/MM})")
        };

        foreach (var esperado in esperados)
        {
            var intervalo = _service.ObterIntervalo(esperado.Periodo);

            Assert.Equal(esperado.Inicio, intervalo.Inicio);
            Assert.Equal(esperado.Fim, intervalo.FimExclusivo);
            Assert.Equal(esperado.Agrupamento, intervalo.Agrupamento);
            Assert.Equal(esperado.Descricao, intervalo.Descricao);
        }
    }

    [Fact]
    public void ObterIntervalo_LimitesDeMesEAno_DevemSerExclusivosEConsecutivos()
    {
        var hoje = Hoje;
        var mesAnterior = _service.ObterIntervalo(DashboardPeriodo.MesAnterior);
        var esteMes = _service.ObterIntervalo(DashboardPeriodo.EsteMes);
        var tresMeses = _service.ObterIntervalo(DashboardPeriodo.Ultimos3Meses);
        var seisMeses = _service.ObterIntervalo(DashboardPeriodo.Ultimos6Meses);
        var anoAtual = _service.ObterIntervalo(DashboardPeriodo.AnoAtual);
        var hojeIntervalo = _service.ObterIntervalo(DashboardPeriodo.Hoje);
        var semana = _service.ObterIntervalo(DashboardPeriodo.SemanaAtual);

        Assert.Equal(mesAnterior.FimExclusivo, esteMes.Inicio);
        Assert.Equal(esteMes.FimExclusivo, tresMeses.FimExclusivo);
        Assert.Equal(esteMes.FimExclusivo, seisMeses.FimExclusivo);
        Assert.Equal(seisMeses.Inicio.AddMonths(6), esteMes.FimExclusivo);
        Assert.Equal(esteMes.Inicio.AddMonths(1), esteMes.FimExclusivo);
        Assert.Equal(new DateTime(hoje.Year + 1, 1, 1), anoAtual.FimExclusivo);
        Assert.Equal(hoje, hojeIntervalo.Inicio);
        Assert.Equal(hoje.AddDays(1), hojeIntervalo.FimExclusivo);
        Assert.Equal(DayOfWeek.Monday, semana.Inicio.DayOfWeek);
        Assert.Equal(7, (semana.FimExclusivo - semana.Inicio).Days);
    }

    [Fact]
    public void ObterIntervalo_PeriodoInvalido_DeveLancarArgumentOutOfRangeException()
    {
        var excecao = Assert.Throws<ArgumentOutOfRangeException>(
            () => _service.ObterIntervalo((DashboardPeriodo)999));

        Assert.Equal("periodo", excecao.ParamName);
    }

    [Fact]
    public void ObterIntervalo_Personalizado_DeveUsarIntervaloFechadoEDescricaoFormatada()
    {
        var inicio = new DateTime(2026, 11, 1);
        var fim = new DateTime(2026, 11, 19);

        var intervalo = _service.ObterIntervalo(DashboardPeriodo.Personalizado, inicio, fim);

        Assert.Equal(inicio, intervalo.Inicio);
        Assert.Equal(fim.AddDays(1), intervalo.FimExclusivo);
        Assert.Equal(DashboardAgrupamento.Dia, intervalo.Agrupamento);
        Assert.Equal("Período personalizado (01/11 a 19/11)", intervalo.Descricao);
    }

    [Fact]
    public void ObterIntervalo_Personalizado_AnosDiferentes_DeveExibirAnoNasDuasDatas()
    {
        var intervalo = _service.ObterIntervalo(
            DashboardPeriodo.Personalizado,
            new DateTime(2025, 12, 31),
            new DateTime(2026, 1, 2));

        Assert.Equal("Período personalizado (31/12/2025 a 02/01/2026)", intervalo.Descricao);
    }

    [Fact]
    public void ObterIntervalo_Personalizado_DatasInvalidas_DeveLancarArgumentException()
    {
        var semInicial = Assert.Throws<ArgumentException>(
            () => _service.ObterIntervalo(DashboardPeriodo.Personalizado, null, Hoje));
        Assert.Equal("dataInicial", semInicial.ParamName);

        var semFinal = Assert.Throws<ArgumentException>(
            () => _service.ObterIntervalo(DashboardPeriodo.Personalizado, Hoje, null));
        Assert.Equal("dataFinal", semFinal.ParamName);

        var invertido = Assert.Throws<ArgumentException>(
            () => _service.ObterIntervalo(DashboardPeriodo.Personalizado, Hoje.AddDays(1), Hoje));
        Assert.Equal("dataInicial", invertido.ParamName);
    }

    [Fact]
    public async Task ObterAsync_PeriodoSemDados_DeveRetornarIndicadoresZeradosESeriesVazias()
    {
        var dados = await _service.ObterAsync(DashboardPeriodo.MesAnterior);

        Assert.Equal(0, dados.EmAndamento.Pedidos);
        Assert.Equal(0, dados.Finalizados.Pedidos);
        Assert.Equal(0, dados.Entregues.Pedidos);
        Assert.Equal(0, dados.Consolidado.Pedidos);
        Assert.Equal(0d, dados.Consolidado.ValorTotal);
        Assert.Empty(dados.SeriesEmAndamento);
        Assert.Empty(dados.SerieFinalizados);
        Assert.Empty(dados.SeriesEntregues);
    }

    [Fact]
    public async Task ObterAsync_ComPedidosEmDiferentesEstados_DeveCalcularIndicadoresEConsolidado()
    {
        var hoje = Hoje;
        var clienteId = await SeedClienteAsync("Cliente");
        var clienteForaDoPeriodo = await SeedClienteAsync("Cliente Fora do Período");
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync(idCategoria);

        var emAndamento = await SeedPedidoAsync(clienteId, dataCriacao: hoje.AddHours(9), valorTotal: 100);
        await SeedItemAsync(emAndamento, produtoId, 2);
        var finalizado = await SeedPedidoAsync(
            clienteId,
            dataCriacao: hoje.AddHours(10),
            dataPedido: hoje.AddHours(11),
            valorTotal: 200);
        await SeedItemAsync(finalizado, produtoId, 3);
        var entregue = await SeedPedidoAsync(
            clienteId,
            dataCriacao: hoje.AddHours(10),
            dataPedido: hoje.AddHours(12),
            dataEntrega: hoje.AddHours(15),
            valorTotal: 300);
        await SeedItemAsync(entregue, produtoId, 4);
        var foraDoPeriodo = await SeedPedidoAsync(
            clienteForaDoPeriodo,
            dataCriacao: hoje.AddMonths(-2),
            valorTotal: 999);
        await SeedItemAsync(foraDoPeriodo, produtoId, 9);

        var dados = await _service.ObterAsync(DashboardPeriodo.EsteMes);

        Assert.Equal(1, dados.EmAndamento.Pedidos);
        Assert.Equal(2, dados.EmAndamento.Pacotes);
        Assert.Equal(100d, dados.EmAndamento.ValorTotal);
        Assert.Equal(1, dados.Finalizados.Pedidos);
        Assert.Equal(3, dados.Finalizados.Pacotes);
        Assert.Equal(200d, dados.Finalizados.ValorTotal);
        Assert.Equal(1, dados.Entregues.Pedidos);
        Assert.Equal(4, dados.Entregues.Pacotes);
        Assert.Equal(300d, dados.Entregues.ValorTotal);

        Assert.Equal(3, dados.Consolidado.Pedidos);
        Assert.Equal(9, dados.Consolidado.Pacotes);
        Assert.Equal(600d, dados.Consolidado.ValorTotal);
        Assert.Equal(
            dados.EmAndamento.Pedidos + dados.Finalizados.Pedidos + dados.Entregues.Pedidos,
            dados.Consolidado.Pedidos);

        Assert.Equal(_service.ObterIntervalo(DashboardPeriodo.EsteMes).Inicio, dados.Intervalo.Inicio);
        Assert.Equal(_service.ObterIntervalo(DashboardPeriodo.EsteMes).FimExclusivo, dados.Intervalo.FimExclusivo);
    }

    [Fact]
    public async Task ObterAsync_LimitesDoIntervalo_DeveIncluirInicioEExcluirFim()
    {
        var intervalo = _service.ObterIntervalo(DashboardPeriodo.MesAnterior);
        var clienteInicio = await SeedClienteAsync("Cliente Início");
        var clienteFim = await SeedClienteAsync("Cliente Fim");

        await SeedPedidoAsync(clienteInicio, dataCriacao: intervalo.Inicio);
        await SeedPedidoAsync(clienteFim, dataCriacao: intervalo.FimExclusivo);
        await SeedPedidoAsync(clienteInicio, dataPedido: intervalo.Inicio);
        await SeedPedidoAsync(clienteInicio, dataPedido: intervalo.FimExclusivo);
        await SeedPedidoAsync(
            clienteInicio,
            dataPedido: intervalo.Inicio,
            dataEntrega: intervalo.Inicio);
        await SeedPedidoAsync(
            clienteInicio,
            dataPedido: intervalo.FimExclusivo,
            dataEntrega: intervalo.FimExclusivo);

        var dados = await _service.ObterAsync(DashboardPeriodo.MesAnterior);

        Assert.Equal(1, dados.EmAndamento.Pedidos);
        Assert.Equal(1, dados.Finalizados.Pedidos);
        Assert.Equal(1, dados.Entregues.Pedidos);
        Assert.Equal(3, dados.Consolidado.Pedidos);
    }

    [Fact]
    public async Task ObterAsync_PeriodoInvalido_DeveLancarArgumentOutOfRangeException()
    {
        var excecao = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => _service.ObterAsync((DashboardPeriodo)999));

        Assert.Equal("periodo", excecao.ParamName);
    }

    [Fact]
    public async Task ObterAsync_Hoje_EmAndamento_DeveIncluirPedidosAbertosIndependenteDaData()
    {
        var hoje = Hoje;
        var clienteAntigo = await SeedClienteAsync("Cliente Antigo");
        var clienteFuturo = await SeedClienteAsync("Cliente Futuro");

        await SeedPedidoAsync(clienteAntigo, dataCriacao: hoje.AddDays(-30));
        await SeedPedidoAsync(clienteFuturo, dataCriacao: hoje.AddDays(30));
        await SeedPedidoAsync(
            clienteAntigo,
            dataCriacao: hoje.AddDays(-1),
            dataPedido: hoje.AddHours(10));

        var dados = await _service.ObterAsync(DashboardPeriodo.Hoje);

        Assert.Equal(2, dados.EmAndamento.Pedidos);
        Assert.Equal(1, dados.Finalizados.Pedidos);
        Assert.Equal(0, dados.Entregues.Pedidos);
    }

    [Fact]
    public async Task ObterAsync_Hoje_Finalizados_DeveIncluirDataPedidoMaiorOuIgualHojeSemLimiteSuperior()
    {
        var hoje = Hoje;
        var clienteId = await SeedClienteAsync("Cliente");

        await SeedPedidoAsync(clienteId, dataPedido: hoje.AddHours(8));
        await SeedPedidoAsync(clienteId, dataPedido: hoje.AddDays(5).AddHours(16));
        await SeedPedidoAsync(clienteId, dataPedido: hoje.AddDays(-1));

        var dados = await _service.ObterAsync(DashboardPeriodo.Hoje);

        Assert.Equal(2, dados.Finalizados.Pedidos);
        var serie = Assert.Single(dados.SerieFinalizados);
        Assert.Equal(24, serie.Pontos.Count);
        Assert.Equal("00:00", serie.Pontos[0].Rotulo);
        Assert.Equal("23:00", serie.Pontos[^1].Rotulo);
        Assert.Equal(1d, serie.Pontos[8].Quantidade);
        Assert.Equal(1d, serie.Pontos[16].Quantidade);
        Assert.Equal(0d, serie.Pontos[9].Quantidade);
        Assert.Equal("Quantidade", serie.ValorPropriedade);
    }

    [Fact]
    public async Task ObterAsync_Hoje_Entregues_DeveIncluirEntregaFuturaSemExigirDataPedido()
    {
        var hoje = Hoje;
        var clienteId = await SeedClienteAsync("Cliente");

        await SeedPedidoAsync(clienteId, dataEntrega: hoje.AddDays(2), valorTotal: 50);

        var dados = await _service.ObterAsync(DashboardPeriodo.Hoje);

        Assert.Equal(1, dados.Entregues.Pedidos);
        Assert.Equal(50d, dados.Entregues.ValorTotal);
        Assert.Equal(3, Assert.Single(dados.SeriesEntregues).Pontos.Count);
    }

    [Fact]
    public async Task ObterAsync_Hoje_Entregues_DeveEstenderSerieAteUltimaEntrega()
    {
        var hoje = Hoje;
        var clienteId = await SeedClienteAsync("Cliente");

        await SeedPedidoAsync(
            clienteId,
            dataPedido: hoje.AddDays(-1),
            dataEntrega: hoje.AddDays(3));

        var dados = await _service.ObterAsync(DashboardPeriodo.Hoje);

        var serie = Assert.Single(dados.SeriesEntregues);
        Assert.Equal(4, serie.Pontos.Count);
        Assert.Equal(hoje.ToString("dd/MM", Cultura), serie.Pontos[0].Rotulo);
        Assert.Equal(hoje.AddDays(3).ToString("dd/MM", Cultura), serie.Pontos[3].Rotulo);
        Assert.Equal(0d, serie.Pontos[0].Quantidade);
        Assert.Equal(1d, serie.Pontos[3].Quantidade);
    }

    [Fact]
    public async Task ObterAsync_Hoje_Entregues_SemEntregaFutura_DeveManterApenasHoje()
    {
        var hoje = Hoje;
        var clienteId = await SeedClienteAsync("Cliente");

        await SeedPedidoAsync(
            clienteId,
            dataPedido: hoje.AddHours(9),
            dataEntrega: hoje.AddHours(14));

        var dados = await _service.ObterAsync(DashboardPeriodo.Hoje);

        var serie = Assert.Single(dados.SeriesEntregues);
        var ponto = Assert.Single(serie.Pontos);
        Assert.Equal(hoje.ToString("dd/MM", Cultura), ponto.Rotulo);
        Assert.Equal(1d, ponto.Quantidade);
    }

    [Fact]
    public async Task ObterAsync_Hoje_EmAndamento_DeveUsarHoraMesmoForaDaFaixaDeOitoAsVinte()
    {
        var hoje = Hoje;
        var clienteSeisDez = await SeedClienteAsync("Cliente");
        var clienteSeisCinquenta = await SeedClienteAsync("Cliente");
        var clienteDez = await SeedClienteAsync("Cliente");
        var clienteVinteEDois = await SeedClienteAsync("Cliente");

        await SeedPedidoAsync(clienteSeisDez, dataCriacao: hoje.AddHours(6).AddMinutes(10));
        await SeedPedidoAsync(clienteSeisCinquenta, dataCriacao: hoje.AddHours(6).AddMinutes(50));
        await SeedPedidoAsync(clienteDez, dataCriacao: hoje.AddHours(10));
        await SeedPedidoAsync(clienteVinteEDois, dataCriacao: hoje.AddHours(22).AddMinutes(15));

        var dados = await _service.ObterAsync(DashboardPeriodo.Hoje);

        var serie = Assert.Single(dados.SeriesEmAndamento);
        var rotulos = serie.Pontos.Select(ponto => ponto.Rotulo).ToArray();
        Assert.Equal(15, rotulos.Length);
        Assert.Equal("06:00", rotulos[0]);
        Assert.Equal("08:00", rotulos[1]);
        Assert.Equal("20:00", rotulos[13]);
        Assert.Equal("22:00", rotulos[14]);
        Assert.Equal(2d, serie.Pontos[0].Quantidade);
        Assert.Equal(1d, serie.Pontos[3].Quantidade);
        Assert.Equal(1d, serie.Pontos[14].Quantidade);
        Assert.Equal("Pacotes", serie.ValorPropriedade);
    }

    [Fact]
    public async Task ObterAsync_SemanaAtual_DeveGerarBucketsDiariosComRotuloDdMm()
    {
        var hoje = Hoje;
        var intervalo = _service.ObterIntervalo(DashboardPeriodo.SemanaAtual);
        var clienteId = await SeedClienteAsync("Cliente");
        await SeedPedidoAsync(clienteId, dataPedido: hoje.AddHours(10));

        var dados = await _service.ObterAsync(DashboardPeriodo.SemanaAtual);

        var serie = Assert.Single(dados.SerieFinalizados);
        Assert.Equal(
            RotulosBucketsDia(intervalo.Inicio, intervalo.FimExclusivo),
            serie.Pontos.Select(ponto => ponto.Rotulo));
        var indiceHoje = (int)(hoje - intervalo.Inicio).TotalDays;
        Assert.Equal(1d, serie.Pontos[indiceHoje].Quantidade);
        Assert.Equal("Quantidade", serie.ValorPropriedade);
    }

    [Fact]
    public async Task ObterAsync_EsteMes_DeveGerarBucketsDiariosComRotuloDiaDoMes()
    {
        var hoje = Hoje;
        var clienteId = await SeedClienteAsync("Cliente");
        await SeedPedidoAsync(clienteId, dataCriacao: hoje.AddHours(9));

        var dados = await _service.ObterAsync(DashboardPeriodo.EsteMes);

        var serie = Assert.Single(dados.SeriesEmAndamento);
        var diasNoMes = DateTime.DaysInMonth(hoje.Year, hoje.Month);
        Assert.Equal(diasNoMes, serie.Pontos.Count);
        Assert.Equal("01", serie.Pontos[0].Rotulo);
        Assert.Equal(diasNoMes.ToString("00", Cultura), serie.Pontos[^1].Rotulo);
        Assert.Equal(1d, serie.Pontos[hoje.Day - 1].Quantidade);
        Assert.Equal(
            new DateTime(hoje.Year, hoje.Month, hoje.Day).ToString("dd/MM/yyyy", Cultura),
            serie.Pontos[hoje.Day - 1].Referencia);
    }

    [Fact]
    public async Task ObterAsync_Ultimos3Meses_DeveGerarBucketsMensaisEmPortugues()
    {
        var hoje = Hoje;
        var intervalo = _service.ObterIntervalo(DashboardPeriodo.Ultimos3Meses);
        var clienteId = await SeedClienteAsync("Cliente");
        await SeedPedidoAsync(
            clienteId,
            dataPedido: hoje.AddHours(10),
            dataEntrega: hoje.AddHours(12));

        var dados = await _service.ObterAsync(DashboardPeriodo.Ultimos3Meses);

        var serie = Assert.Single(dados.SeriesEntregues);
        Assert.Equal(
            RotulosBucketsMes(intervalo.Inicio, intervalo.FimExclusivo),
            serie.Pontos.Select(ponto => ponto.Rotulo));
        Assert.Equal(
            ReferenciaMes(new DateTime(hoje.Year, hoje.Month, 1)),
            serie.Pontos[^1].Referencia);
        Assert.StartsWith(NomeMes(hoje.Month), serie.Pontos[^1].Referencia);
        Assert.Equal("Pacotes", serie.ValorPropriedade);
    }

    [Fact]
    public async Task ObterAsync_Ultimos6Meses_DeveUsarAgrupamentoMensalNasSeriesEmAndamento()
    {
        var hoje = Hoje;
        var intervalo = _service.ObterIntervalo(DashboardPeriodo.Ultimos6Meses);
        var clienteId = await SeedClienteAsync("Cliente");
        await SeedPedidoAsync(clienteId, dataCriacao: hoje.AddHours(9));

        var dados = await _service.ObterAsync(DashboardPeriodo.Ultimos6Meses);

        var serie = Assert.Single(dados.SeriesEmAndamento);
        Assert.Equal(
            RotulosBucketsMes(intervalo.Inicio, intervalo.FimExclusivo),
            serie.Pontos.Select(ponto => ponto.Rotulo));
        Assert.Equal(6, serie.Pontos.Count);
        Assert.Equal("Pacotes", serie.ValorPropriedade);
    }

    [Fact]
    public async Task ObterAsync_AnoAtual_DeveUsarAgrupamentoMensalNasSeriesEmAndamento()
    {
        var hoje = Hoje;
        var clienteId = await SeedClienteAsync("Cliente");
        await SeedPedidoAsync(clienteId, dataCriacao: hoje.AddHours(9));

        var dados = await _service.ObterAsync(DashboardPeriodo.AnoAtual);

        var serie = Assert.Single(dados.SeriesEmAndamento);
        Assert.Equal(hoje.Month, serie.Pontos.Count);
        Assert.Equal(RotuloMes(new DateTime(hoje.Year, 1, 1)), serie.Pontos[0].Rotulo);
        Assert.Equal(RotuloMes(hoje), serie.Pontos[^1].Rotulo);
        Assert.Equal("Pacotes", serie.ValorPropriedade);
    }

    [Fact]
    public async Task ObterAsync_AnoAtual_DeveOcultarMesesFuturosSemDados()
    {
        var hoje = Hoje;
        var clienteId = await SeedClienteAsync("Cliente");
        await SeedPedidoAsync(clienteId, dataPedido: new DateTime(hoje.Year, 1, 10));

        var dados = await _service.ObterAsync(DashboardPeriodo.AnoAtual);

        var serie = Assert.Single(dados.SerieFinalizados);
        Assert.Equal(hoje.Month, serie.Pontos.Count);
        Assert.Equal(RotuloMes(new DateTime(hoje.Year, 1, 1)), serie.Pontos[0].Rotulo);
        Assert.Equal(RotuloMes(hoje), serie.Pontos[^1].Rotulo);
    }

    [Fact]
    public async Task ObterAsync_AnoAtual_DeveManterMesFuturoComDados()
    {
        var hoje = Hoje;
        var clienteId = await SeedClienteAsync("Cliente");
        await SeedPedidoAsync(clienteId, dataPedido: new DateTime(hoje.Year, 1, 10));

        if (hoje.Month < 12)
        {
            await SeedPedidoAsync(
                clienteId,
                dataPedido: new DateTime(hoje.Year, hoje.Month + 1, 10));
        }

        var dados = await _service.ObterAsync(DashboardPeriodo.AnoAtual);

        var serie = Assert.Single(dados.SerieFinalizados);
        if (hoje.Month < 12)
        {
            var futuro = new DateTime(hoje.Year, hoje.Month + 1, 1);
            Assert.Equal(hoje.Month + 1, serie.Pontos.Count);
            Assert.Equal(RotuloMes(futuro), serie.Pontos[^1].Rotulo);
            Assert.Equal(1d, serie.Pontos[^1].Quantidade);
        }
        else
        {
            Assert.Equal(12, serie.Pontos.Count);
        }
    }

    [Fact]
    public async Task ObterAsync_DeveAgruparSeriesPorClienteEOrdenarPorNome()
    {
        var hoje = Hoje;
        var carlos = await SeedClienteAsync("Carlos");
        var ana = await SeedClienteAsync("Ana");
        var anaSegundoPedido = await SeedClienteAsync("Ana");
        var bruno = await SeedClienteAsync("Bruno");
        var idCategoria = await SeedCategoriaAsync();
        var produtoId = await SeedProdutoAsync(idCategoria);

        var pedidoCarlos = await SeedPedidoAsync(carlos, dataCriacao: hoje.AddHours(9));
        await SeedItemAsync(pedidoCarlos, produtoId, 4);
        var pedidoAnaUm = await SeedPedidoAsync(ana, dataCriacao: hoje.AddHours(10));
        await SeedItemAsync(pedidoAnaUm, produtoId, 2);
        var pedidoAnaDois = await SeedPedidoAsync(anaSegundoPedido, dataCriacao: hoje.AddHours(11));
        await SeedItemAsync(pedidoAnaDois, produtoId, 3);
        var pedidoBruno = await SeedPedidoAsync(bruno, dataCriacao: hoje.AddHours(12));
        await SeedItemAsync(pedidoBruno, produtoId, 1);

        var dados = await _service.ObterAsync(DashboardPeriodo.EsteMes);

        Assert.Equal(new[] { "Ana", "Bruno", "Carlos" }, dados.SeriesEmAndamento.Select(serie => serie.Titulo));
        var serieAna = dados.SeriesEmAndamento.Single(serie => serie.Titulo == "Ana");
        var pontoAna = serieAna.Pontos[hoje.Day - 1];
        Assert.Equal(2d, pontoAna.Quantidade);
        Assert.Equal(5d, pontoAna.Pacotes);
        Assert.Equal("Ana", pontoAna.Cliente);
        Assert.Equal(
            4d,
            dados.SeriesEmAndamento.Single(serie => serie.Titulo == "Carlos").Pontos[hoje.Day - 1].Pacotes);
    }

    [Fact]
    public async Task ObterAsync_SemItens_DeveConsiderarZeroPacotes()
    {
        var hoje = Hoje;
        var clienteId = await SeedClienteAsync("Cliente");
        await SeedPedidoAsync(clienteId, dataCriacao: hoje.AddHours(9));

        var dados = await _service.ObterAsync(DashboardPeriodo.EsteMes);

        Assert.Equal(0, dados.EmAndamento.Pacotes);
        var serie = Assert.Single(dados.SeriesEmAndamento);
        var ponto = serie.Pontos[hoje.Day - 1];
        Assert.Equal(0d, ponto.Pacotes);
        Assert.Equal(1d, ponto.Quantidade);
    }

    [Fact]
    public async Task ObterAsync_PedidoComClienteInexistente_DeveSerIgnorado()
    {
        var hoje = Hoje;
        var clienteId = await SeedClienteAsync("Cliente Real");
        var pedidoId = await SeedPedidoAsync(clienteId, dataCriacao: hoje.AddHours(10));

        var usuario = new UsuarioModel
        {
            IdUsuario = 900001,
            Nome = "SemCliente",
            Email = "semcliente@teste.com",
            Senha = "senha-teste"
        };
        await _database.SeedAsync(usuario);
        await _database.ExecuteSqlAsync($"""
            PRAGMA foreign_keys = OFF;
            UPDATE "Pedido" SET "IdCliente" = {usuario.IdUsuario} WHERE "IdPedido" = {pedidoId};
            """);

        var dados = await _service.ObterAsync(DashboardPeriodo.EsteMes);

        Assert.Equal(0, dados.EmAndamento.Pedidos);
        Assert.Empty(dados.SeriesEmAndamento);
    }

    [Fact]
    public async Task ObterAsync_Personalizado_DeveConsiderarAteOFimDoDiaFinal()
    {
        var inicio = new DateTime(Hoje.Year, Hoje.Month, 1);
        var fim = inicio.AddDays(10);
        var clienteInicio = await SeedClienteAsync("Cliente");
        var clienteFim = await SeedClienteAsync("Cliente");
        var clienteDepoisDoFim = await SeedClienteAsync("Cliente");
        var clienteAntesDoInicio = await SeedClienteAsync("Cliente");

        await SeedPedidoAsync(clienteInicio, dataCriacao: inicio, valorTotal: 100);
        await SeedPedidoAsync(
            clienteFim,
            dataCriacao: fim.AddHours(23).AddMinutes(59).AddSeconds(59),
            valorTotal: 200);
        await SeedPedidoAsync(clienteDepoisDoFim, dataCriacao: fim.AddDays(1), valorTotal: 300);
        await SeedPedidoAsync(clienteAntesDoInicio, dataCriacao: inicio.AddDays(-1), valorTotal: 400);

        var dados = await _service.ObterAsync(DashboardPeriodo.Personalizado, inicio, fim);

        Assert.Equal(2, dados.EmAndamento.Pedidos);
        Assert.Equal(300d, dados.EmAndamento.ValorTotal);
        Assert.Equal(inicio, dados.Intervalo.Inicio);
        Assert.Equal(fim.AddDays(1), dados.Intervalo.FimExclusivo);
        Assert.Equal(
            $"Período personalizado ({inicio.ToString("dd/MM", Cultura)} a {fim.ToString("dd/MM", Cultura)})",
            dados.Intervalo.Descricao);
        var serie = Assert.Single(dados.SeriesEmAndamento);
        Assert.Equal(RotulosBucketsDia(inicio, fim.AddDays(1)), serie.Pontos.Select(ponto => ponto.Rotulo));
    }

    [Fact]
    public async Task ObterAsync_Personalizado_DeveAtualizarTodosOsIndicadores()
    {
        var inicio = new DateTime(Hoje.Year, Hoje.Month, 1);
        var fim = inicio.AddDays(5);
        var clienteId = await SeedClienteAsync("Cliente");
        var clienteForaDoPeriodo = await SeedClienteAsync("Cliente Fora do Período");

        await SeedPedidoAsync(clienteId, dataCriacao: inicio.AddHours(9), valorTotal: 100);
        await SeedPedidoAsync(
            clienteId,
            dataCriacao: inicio.AddHours(10),
            dataPedido: inicio.AddHours(11),
            valorTotal: 200);
        await SeedPedidoAsync(
            clienteId,
            dataCriacao: inicio.AddHours(10),
            dataPedido: inicio.AddHours(12),
            dataEntrega: inicio.AddHours(15),
            valorTotal: 300);
        await SeedPedidoAsync(clienteForaDoPeriodo, dataCriacao: inicio.AddDays(-1), valorTotal: 999);

        var dados = await _service.ObterAsync(DashboardPeriodo.Personalizado, inicio, fim);

        Assert.Equal(1, dados.EmAndamento.Pedidos);
        Assert.Equal(100d, dados.EmAndamento.ValorTotal);
        Assert.Equal(1, dados.Finalizados.Pedidos);
        Assert.Equal(200d, dados.Finalizados.ValorTotal);
        Assert.Equal(1, dados.Entregues.Pedidos);
        Assert.Equal(300d, dados.Entregues.ValorTotal);
        Assert.Equal(3, dados.Consolidado.Pedidos);
        Assert.Equal(600d, dados.Consolidado.ValorTotal);
    }
}
