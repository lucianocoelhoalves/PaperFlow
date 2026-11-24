using System.Diagnostics;
using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PaperFlow.Services;

namespace PaperFlow.Tests;

public class ViaCepServiceTests
{
    [Fact]
    public async Task ConsultarAsync_ComBaseConfigurada_DeveUsarUrlConfigurada()
    {
        Uri? uri = null;
        using var client = new HttpClient(new StubHandler((request, _) =>
        {
            uri = request.RequestUri;
            return Task.FromResult(Json("{\"logradouro\":\"Rua A\",\"bairro\":\"Centro\",\"localidade\":\"Curitiba\",\"uf\":\"PR\"}"));
        }));

        var service = CriarServico(client, "https://cep.exemplo.local/ws/");

        var resultado = await service.ConsultarAsync("01001-000");

        Assert.Equal("https://cep.exemplo.local/ws/01001000/json/", uri?.ToString());
        Assert.Equal(ViaCepStatus.Sucesso, resultado.Status);
        Assert.Equal("Rua A", resultado.Logradouro);
        Assert.Equal("Centro", resultado.Bairro);
        Assert.Equal("Curitiba", resultado.Localidade);
        Assert.Equal("PR", resultado.Uf);
    }

    [Fact]
    public async Task ConsultarAsync_SemBaseConfigurada_DeveUsarUrlPadrao()
    {
        Uri? uri = null;
        using var client = new HttpClient(new StubHandler((request, _) =>
        {
            uri = request.RequestUri;
            return Task.FromResult(Json("{\"erro\":false}"));
        }));

        var service = CriarServico(client);

        var resultado = await service.ConsultarAsync("01001000");

        Assert.Equal("https://viacep.com.br/ws/01001000/json/", uri?.ToString());
        Assert.Equal(ViaCepStatus.Sucesso, resultado.Status);
    }

    [Fact]
    public async Task ConsultarAsync_ComCepNaoEncontrado_DeveRetornarNaoEncontrado()
    {
        using var client = new HttpClient(new StubHandler((_, _) =>
            Task.FromResult(Json("{\"erro\":true}"))));

        var service = CriarServico(client);

        var resultado = await service.ConsultarAsync("00000000");

        Assert.Equal(ViaCepStatus.NaoEncontrado, resultado.Status);
    }

    [Fact]
    public async Task ConsultarAsync_ComFalhaHttp_DeveRetornarIndisponivel()
    {
        using var client = new HttpClient(new StubHandler((_, _) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException())));

        var service = CriarServico(client);

        var resultado = await service.ConsultarAsync("01001000");

        Assert.Equal(ViaCepStatus.Indisponivel, resultado.Status);
    }

    [Fact]
    public async Task ConsultarAsync_ComTimeout_DeveRetornarIndisponivel()
    {
        using var client = new HttpClient(new StubHandler((_, _) =>
            Task.FromException<HttpResponseMessage>(new TaskCanceledException())));

        var service = CriarServico(client);

        var resultado = await service.ConsultarAsync("01001000");

        Assert.Equal(ViaCepStatus.Indisponivel, resultado.Status);
    }

    [Fact]
    public async Task ConsultarAsync_ComActivityAtiva_DevePropagarTraceparent()
    {
        await using var servidor = await TraceTestServer.CriarAsync();
        var servicos = new ServiceCollection();
        servicos.AddHttpClient();
        using var provider = servicos.BuildServiceProvider();
        var baseUrl = new Uri(servidor.BaseAddress, "ws/").ToString();
        var service = CriarServico(provider.GetRequiredService<IHttpClientFactory>(), baseUrl);
        using var activity = new Activity("consulta-cep").Start();

        var resultado = await service.ConsultarAsync("01001000");

        Assert.Equal(ViaCepStatus.Sucesso, resultado.Status);
        Assert.True(ActivityContext.TryParse(servidor.UltimoTraceparent, null, out var contexto));
        Assert.Equal(activity.TraceId, contexto.TraceId);
        Assert.NotEqual(activity.SpanId, contexto.SpanId);
    }

    private static ViaCepService CriarServico(IHttpClientFactory factory, string? baseUrl = null)
    {
        var valores = new Dictionary<string, string?>();
        if (baseUrl != null)
        {
            valores["ViaCep:BaseUrl"] = baseUrl;
        }

        var configuracao = new ConfigurationBuilder()
            .AddInMemoryCollection(valores)
            .Build();

        return new ViaCepService(factory, configuracao);
    }

    private static ViaCepService CriarServico(HttpClient client, string? baseUrl = null)
    {
        var valores = new Dictionary<string, string?>();
        if (baseUrl != null)
        {
            valores["ViaCep:BaseUrl"] = baseUrl;
        }

        var configuracao = new ConfigurationBuilder()
            .AddInMemoryCollection(valores)
            .Build();

        return new ViaCepService(new StubHttpClientFactory(client), configuracao);
    }

    private static HttpResponseMessage Json(string conteudo) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(conteudo, Encoding.UTF8, "application/json")
        };

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpClient _client;

        public StubHttpClientFactory(HttpClient client) => _client = client;

        public HttpClient CreateClient(string name) => _client;
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) =>
            _handler = handler;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            _handler(request, cancellationToken);
    }
}
