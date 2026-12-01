using System.Reflection;
using Microsoft.Extensions.Logging;
using Npgsql;
using PaperFlow.Components.Pages;
using PaperFlow.Services;
using PaperFlow.Services.Enums;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class HomeTests
{
    [Fact]
    public async Task CarregarAsync_QuandoApiFalha_DeveNotificarERegistrarLogSemDadosSensiveis()
    {
        var api = new ApiFalso();
        var notificacoes = new NotificacoesFalso();
        var logger = new TestLogger<Home>();
        var pagina = new Home();

        DefinirMembro(pagina, "Api", api);
        DefinirMembro(pagina, "Notificacoes", notificacoes);
        DefinirMembro(pagina, "Logger", logger);

        var metodo = typeof(Home).GetMethod(
            "CarregarAsync",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("CarregarAsync não encontrado.");

        await (metodo.Invoke(pagina, null) as Task
            ?? throw new InvalidOperationException("CarregarAsync não retornou Task."));

        var erro = Assert.Single(notificacoes.Erros);
        Assert.Equal("Não foi possível carregar os dados do dashboard.", erro);
        Assert.Null(ObterMembro(pagina, "Dados"));
        Assert.Equal(false, ObterMembro(pagina, "Carregando"));
        Assert.Equal(false, ObterMembro(pagina, "Atualizando"));

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Null(entry.Exception);
        Assert.Contains("Falha ao carregar o dashboard.", entry.Message);
        Assert.Equal("System.InvalidOperationException", entry.Values["ExceptionType"]);
        Assert.Equal("Npgsql.PostgresException", entry.Values["DatabaseExceptionType"]);
        Assert.Equal("23505", entry.Values["SqlState"]);
        Assert.DoesNotContain("senha-secreta", entry.Message);
        Assert.DoesNotContain("detalhe-secreto", entry.Message);
        Assert.DoesNotContain("senha-secreta", entry.Values.Values.OfType<string>());
        Assert.DoesNotContain("detalhe-secreto", entry.Values.Values.OfType<string>());
    }

    public static IEnumerable<object[]> PaginasComTratamentoDeFalha => new[]
    {
        new object[] { typeof(Categorias) },
        new object[] { typeof(Clientes) },
        new object[] { typeof(Produtos) },
        new object[] { typeof(Enderecos) },
        new object[] { typeof(Pedidos) },
        new object[] { typeof(JobsAgendados) }
    };

    [Theory]
    [MemberData(nameof(PaginasComTratamentoDeFalha))]
    public async Task CarregarAsync_QuandoApiFalha_DeveRegistrarLogSeguroNaPagina(Type tipoPagina)
    {
        var pagina = Activator.CreateInstance(tipoPagina)!;
        var notificacoes = new NotificacoesFalso();
        var logger = Activator.CreateInstance(typeof(TestLogger<>).MakeGenericType(tipoPagina))!;

        DefinirMembro(pagina, "Api", new ApiFalso());
        DefinirMembro(pagina, "Notificacoes", notificacoes);
        DefinirMembro(pagina, "Logger", logger);

        await InvocarCarregarAsync(pagina);

        Assert.Single(notificacoes.Erros);
        var entries = Assert.IsAssignableFrom<IReadOnlyList<TestLogEntry>>(
            ObterMembro(logger, "Entries"));
        var entry = Assert.Single(entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Null(entry.Exception);
        Assert.Contains("Falha ao carregar", entry.Message);
        Assert.Equal("System.InvalidOperationException", entry.Values["ExceptionType"]);
        Assert.Equal("Npgsql.PostgresException", entry.Values["DatabaseExceptionType"]);
        Assert.Equal("23505", entry.Values["SqlState"]);
        Assert.DoesNotContain("senha-secreta", entry.Message);
        Assert.DoesNotContain("detalhe-secreto", entry.Message);
        Assert.DoesNotContain("senha-secreta", entry.Values.Values.OfType<string>());
        Assert.DoesNotContain("detalhe-secreto", entry.Values.Values.OfType<string>());
    }

    [Fact]
    public void ErrosIntervalo_SemDatas_DeveUsarMensagemCanonicaDaApplication()
    {
        var pagina = new Home();
        DefinirMembro(pagina, "ValidadorPeriodo", new DashboardPeriodoValidator());
        DefinirMembro(pagina, "Periodo", DashboardPeriodo.Personalizado);
        DefinirMembro(pagina, "DataInicial", null);
        DefinirMembro(pagina, "DataFinal", null);

        Assert.Equal(
            "Informe a data inicial e a data final do período personalizado.",
            ObterMembro(pagina, "MensagemErroIntervalo"));
        Assert.True((bool)ObterMembro(pagina, "DataInicialInvalida")!);
        Assert.True((bool)ObterMembro(pagina, "DataFinalInvalida")!);
        Assert.False((bool)ObterMembro(pagina, "IntervaloPersonalizadoValido")!);
    }

    [Fact]
    public void ErrosIntervalo_DatasInvertidas_DeveUsarMensagemCanonicaDaApplication()
    {
        var pagina = new Home();
        DefinirMembro(pagina, "ValidadorPeriodo", new DashboardPeriodoValidator());
        DefinirMembro(pagina, "Periodo", DashboardPeriodo.Personalizado);
        DefinirMembro(pagina, "DataInicial", new DateTime(2026, 11, 20));
        DefinirMembro(pagina, "DataFinal", new DateTime(2026, 11, 19));

        Assert.Equal(
            "A data inicial não pode ser maior que a data final.",
            ObterMembro(pagina, "MensagemErroIntervalo"));
        Assert.True((bool)ObterMembro(pagina, "DataInicialInvalida")!);
        Assert.False((bool)ObterMembro(pagina, "DataFinalInvalida")!);
    }

    [Fact]
    public async Task CarregarAsync_PersonalizadoInvalido_NaoDeveConsultarApiNemNotificar()
    {
        var notificacoes = new NotificacoesFalso();
        var logger = new TestLogger<Home>();
        var pagina = new Home();
        DefinirMembro(pagina, "Api", new ApiFalso());
        DefinirMembro(pagina, "Notificacoes", notificacoes);
        DefinirMembro(pagina, "Logger", logger);
        DefinirMembro(pagina, "ValidadorPeriodo", new DashboardPeriodoValidator());
        DefinirMembro(pagina, "Periodo", DashboardPeriodo.Personalizado);
        DefinirMembro(pagina, "DataInicial", null);
        DefinirMembro(pagina, "DataFinal", new DateTime(2026, 11, 26));

        await InvocarCarregarAsync(pagina);

        Assert.Empty(notificacoes.Erros);
        Assert.Empty(logger.Entries);
        Assert.Null(ObterMembro(pagina, "Dados"));
    }

    private static async Task InvocarCarregarAsync(object pagina)
    {
        var metodo = pagina.GetType().GetMethod(
            "CarregarAsync",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("CarregarAsync não encontrado.");

        await (metodo.Invoke(pagina, null) as Task
            ?? throw new InvalidOperationException("CarregarAsync não retornou Task."));
    }

    private static void DefinirMembro(object destino, string nome, object? valor)
    {
        var tipo = destino.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        var propriedade = tipo.GetProperty(nome, flags);
        if (propriedade is not null)
        {
            propriedade.SetValue(destino, valor);
            return;
        }

        var campo = tipo.GetField(nome, flags)
            ?? throw new InvalidOperationException($"{nome} não encontrado.");
        campo.SetValue(destino, valor);
    }

    private static object? ObterMembro(object origem, string nome)
    {
        var tipo = origem.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        var propriedade = tipo.GetProperty(nome, flags);
        if (propriedade is not null)
        {
            return propriedade.GetValue(origem);
        }

        var campo = tipo.GetField(nome, flags)
            ?? throw new InvalidOperationException($"{nome} não encontrado.");
        return campo.GetValue(origem);
    }

    private sealed class ApiFalso : IApiClient
    {
        public Exception Falha { get; } = new InvalidOperationException(
            "senha-secreta",
            new PostgresException("detalhe-secreto", "ERROR", "ERROR", "23505"));

        public Task<T> GetAsync<T>(string rota) => Task.FromException<T>(Falha);

        public Task<ServiceResult> PostAsync(string rota, object corpo) =>
            Task.FromException<ServiceResult>(new NotSupportedException());

        public Task<ServiceResult> PutAsync(string rota, object corpo) =>
            Task.FromException<ServiceResult>(new NotSupportedException());

        public Task<ServiceResult> DeleteAsync(string rota) =>
            Task.FromException<ServiceResult>(new NotSupportedException());

        public Task<ServiceResult<T>> PostAsync<T>(string rota, object corpo) =>
            Task.FromException<ServiceResult<T>>(new NotSupportedException());
    }

    private sealed class NotificacoesFalso : IAppNotificationService
    {
        public List<string> Erros { get; } = new();

        public void Success(string detail, string summary = "Sucesso")
        {
        }

        public void Error(string detail, string summary = "Erro") => Erros.Add(detail);

        public void Warning(string detail, string summary = "Atenção")
        {
        }

        public void Info(string detail, string summary = "Informação")
        {
        }

        public void Resultado(ServiceResult resultado, string summarySucesso = "Sucesso")
        {
        }
    }
}
