using System.Reflection;
using Microsoft.Extensions.Logging;
using PaperFlow.Components.Pages;
using PaperFlow.Services;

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
        Assert.Same(api.Falha, entry.Exception);
        Assert.Contains("Falha ao carregar o dashboard.", entry.Message);
        Assert.DoesNotContain("senha-secreta", entry.Message);
        Assert.DoesNotContain("senha-secreta", entry.Values.Values.OfType<string>());
    }

    private static void DefinirMembro(object destino, string nome, object valor)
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
        public InvalidOperationException Falha { get; } = new("senha-secreta");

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
