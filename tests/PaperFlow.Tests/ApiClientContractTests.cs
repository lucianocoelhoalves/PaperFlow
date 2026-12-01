using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Components;
using PaperFlow.Models;
using PaperFlow.Services;

namespace PaperFlow.Tests;

public class ApiClientContractTests
{
    [Fact]
    public async Task GetAsync_DevePrefixarApiENormalizarBarraInicialDaRota()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json("\"ok\"")));
        var cliente = CriarCliente(handler);

        var valor = await cliente.GetAsync<string>("/categorias");

        Assert.Equal("ok", valor);
        Assert.Equal(HttpMethod.Get, handler.UltimoMetodo);
        Assert.Equal(new Uri("http://localhost/api/categorias"), handler.UltimaUri);
    }

    [Fact]
    public async Task GetAsync_ComNotFound_DeveRetornarValorPadrao()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json("null", HttpStatusCode.NotFound)));
        var cliente = CriarCliente(handler);

        var categoria = await cliente.GetAsync<CategoriaModel>("categorias/99");

        Assert.Null(categoria);
        Assert.Equal(new Uri("http://localhost/api/categorias/99"), handler.UltimaUri);
    }

    [Fact]
    public async Task GetAsync_ComErroHttp_DeveLancarHttpRequestException()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json("{}", HttpStatusCode.InternalServerError)));
        var cliente = CriarCliente(handler);

        await Assert.ThrowsAsync<HttpRequestException>(
            () => cliente.GetAsync<CategoriaModel>("categorias"));
    }

    [Fact]
    public async Task GetAsync_ComProblemDetails_DeveLancarMensagemSeguraDoProblema()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json(
            """{"title":"Falha","status":400,"detail":"Período inválido."}""",
            HttpStatusCode.BadRequest)));
        var cliente = CriarCliente(handler);

        var excecao = await Assert.ThrowsAsync<HttpRequestException>(
            () => cliente.GetAsync<CategoriaModel>("categorias"));

        Assert.Equal("Período inválido.", excecao.Message);
        Assert.Equal(HttpStatusCode.BadRequest, excecao.StatusCode);
    }

    [Fact]
    public async Task GetAsync_ComJsonInvalido_DeveLancarMensagemDeRespostaInvalida()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json("{invalido")));
        var cliente = CriarCliente(handler);

        var excecao = await Assert.ThrowsAsync<InvalidOperationException>(
            () => cliente.GetAsync<CategoriaModel>("categorias"));

        Assert.Equal("A API retornou uma resposta inválida.", excecao.Message);
    }

    [Fact]
    public async Task GetAsync_ComErroNaoJson_DeveLancarMensagemGenericaSemExporCorpo()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(
            Texto("senha-secreta", HttpStatusCode.BadRequest)));
        var cliente = CriarCliente(handler);

        var excecao = await Assert.ThrowsAsync<HttpRequestException>(
            () => cliente.GetAsync<CategoriaModel>("categorias"));

        Assert.Equal("Erro 400 ao chamar a API.", excecao.Message);
        Assert.DoesNotContain("senha-secreta", excecao.Message);
    }

    [Fact]
    public async Task GetAsync_ComCorpoJsonNulo_DeveLancarMensagemDeRespostaVazia()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json("null")));
        var cliente = CriarCliente(handler);

        var excecao = await Assert.ThrowsAsync<InvalidOperationException>(
            () => cliente.GetAsync<CategoriaModel>("categorias"));

        Assert.Equal("A API retornou uma resposta vazia.", excecao.Message);
    }

    [Fact]
    public async Task PostAsync_DeveEnviarJsonEConverterApiResultEmServiceResult()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(
            Json("""{"success":true,"message":"Salvo.","errors":{}}""")));
        var cliente = CriarCliente(handler);

        var resultado = await cliente.PostAsync("categorias", new { nome = "Bebidas" });

        Assert.True(resultado.Success);
        Assert.Equal("Salvo.", resultado.Message);
        Assert.Equal(HttpMethod.Post, handler.UltimoMetodo);
        Assert.Equal(new Uri("http://localhost/api/categorias"), handler.UltimaUri);
        Assert.Contains("\"nome\":\"Bebidas\"", handler.UltimoCorpo);
    }

    [Fact]
    public async Task PostAsyncGenerico_DeveConverterValorDoApiResult()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(
            Json("""{"success":true,"message":null,"errors":{},"value":42}""")));
        var cliente = CriarCliente(handler);

        var resultado = await cliente.PostAsync<int>("pedidos", new { clienteId = 7 });

        Assert.True(resultado.Success);
        Assert.Equal(42, resultado.Value);
        Assert.Null(resultado.Message);
    }

    [Fact]
    public async Task PostAsync_ComErroNaoJson_DeveRetornarMensagemGenericaSemExporCorpo()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(
            Texto("senha-secreta", HttpStatusCode.InternalServerError)));
        var cliente = CriarCliente(handler);

        var resultado = await cliente.PostAsync("categorias", new { nome = "Bebidas" });

        Assert.False(resultado.Success);
        Assert.Equal("Erro 500 ao chamar a API.", resultado.Message);
        Assert.DoesNotContain("senha-secreta", resultado.Message);
    }

    [Fact]
    public async Task PostAsync_ComProblemDetails_DeveRetornarDetalheSeguroDoProblema()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json(
            """{"type":"https://httpstatuses.com/400","title":"Requisição inválida","status":400,"detail":"Informe os dados obrigatórios."}""",
            HttpStatusCode.BadRequest)));
        var cliente = CriarCliente(handler);

        var resultado = await cliente.PostAsync("categorias", new { nome = "Bebidas" });

        Assert.False(resultado.Success);
        Assert.Equal("Informe os dados obrigatórios.", resultado.Message);
    }

    [Fact]
    public async Task PostAsyncGenerico_ComProblemDetails_DeveRetornarDetalheSeguroDoProblema()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json(
            """{"title":"Requisição inválida","status":400,"detail":"Informe os dados obrigatórios."}""",
            HttpStatusCode.BadRequest)));
        var cliente = CriarCliente(handler);

        var resultado = await cliente.PostAsync<int>("pedidos", new { clienteId = 7 });

        Assert.False(resultado.Success);
        Assert.Equal("Informe os dados obrigatórios.", resultado.Message);
        Assert.Equal(0, resultado.Value);
    }

    [Fact]
    public async Task PostAsync_ComJsonInvalido_DeveRetornarMensagemDeRespostaInvalida()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json("{invalido")));
        var cliente = CriarCliente(handler);

        var resultado = await cliente.PostAsync("categorias", new { nome = "Bebidas" });

        Assert.False(resultado.Success);
        Assert.Equal("A API retornou uma resposta inválida.", resultado.Message);
    }

    [Fact]
    public async Task PostAsync_ComCorpoVazio_DeveRetornarMensagemDeRespostaVazia()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json("")));
        var cliente = CriarCliente(handler);

        var resultado = await cliente.PostAsync("categorias", new { nome = "Bebidas" });

        Assert.False(resultado.Success);
        Assert.Equal("A API retornou uma resposta vazia.", resultado.Message);
    }

    [Fact]
    public async Task PostAsync_ComJsonNulo_DeveRetornarMensagemDeRespostaVazia()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json("null")));
        var cliente = CriarCliente(handler);

        var resultado = await cliente.PostAsync("categorias", new { nome = "Bebidas" });

        Assert.False(resultado.Success);
        Assert.Equal("A API retornou uma resposta vazia.", resultado.Message);
    }

    [Fact]
    public async Task DeleteAsync_DeveEnviarSemCorpoEConverterApiResultDeFalha()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(
            Json("""{"success":false,"message":"Não é possível excluir.","errors":{}}""")));
        var cliente = CriarCliente(handler);

        var resultado = await cliente.DeleteAsync("categorias/4");

        Assert.False(resultado.Success);
        Assert.Equal("Não é possível excluir.", resultado.Message);
        Assert.Equal(HttpMethod.Delete, handler.UltimoMetodo);
        Assert.Equal(new Uri("http://localhost/api/categorias/4"), handler.UltimaUri);
        Assert.Null(handler.UltimoCorpo);
    }

    private static ApiClient CriarCliente(StubHandler handler)
    {
        var httpClient = new HttpClient(handler);
        var factory = new StubHttpClientFactory(httpClient);
        return new ApiClient(factory, new NavigationFalso(new Uri("http://localhost/")));
    }

    private static HttpResponseMessage Json(string conteudo, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status)
        {
            Content = new StringContent(conteudo, Encoding.UTF8, "application/json")
        };

    private static HttpResponseMessage Texto(string conteudo, HttpStatusCode status) =>
        new(status)
        {
            Content = new StringContent(conteudo, Encoding.UTF8, "text/plain")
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

        public HttpMethod? UltimoMetodo { get; private set; }

        public Uri? UltimaUri { get; private set; }

        public string? UltimoCorpo { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            UltimoMetodo = request.Method;
            UltimaUri = request.RequestUri;
            UltimoCorpo = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return await _handler(request, cancellationToken);
        }
    }

    private sealed class NavigationFalso : NavigationManager
    {
        public NavigationFalso(Uri baseUri) => Initialize(baseUri.ToString(), baseUri.ToString());
    }
}
