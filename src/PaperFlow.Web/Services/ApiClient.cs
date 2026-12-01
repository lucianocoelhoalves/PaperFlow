using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Mvc;

namespace PaperFlow.Services;

public interface IApiClient
{
    Task<T> GetAsync<T>(string rota);
    Task<ServiceResult> PostAsync(string rota, object corpo);
    Task<ServiceResult> PutAsync(string rota, object corpo);
    Task<ServiceResult> DeleteAsync(string rota);
    Task<ServiceResult<T>> PostAsync<T>(string rota, object corpo);
}

public sealed class ApiClient : IApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IHttpClientFactory _factory;
    private readonly NavigationManager _navigation;

    public ApiClient(IHttpClientFactory factory, NavigationManager navigation)
    {
        _factory = factory;
        _navigation = navigation;
    }

    public async Task<T> GetAsync<T>(string rota)
    {
        using var resposta = await _factory.CreateClient().GetAsync(Url(rota));
        if (resposta.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return default;
        }

        if (!resposta.IsSuccessStatusCode)
        {
            var mensagem = await ObterMensagemErroAsync(resposta);
            throw new HttpRequestException(mensagem, null, resposta.StatusCode);
        }

        var conteudo = await resposta.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(conteudo) || conteudo.Trim() == "null")
        {
            throw new InvalidOperationException("A API retornou uma resposta vazia.");
        }

        try
        {
            return JsonSerializer.Deserialize<T>(conteudo, JsonOptions)
                ?? throw new InvalidOperationException("A API retornou uma resposta vazia.");
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("A API retornou uma resposta inválida.");
        }
    }

    public async Task<ServiceResult> PostAsync(string rota, object corpo) =>
        (await EnviarAsync(HttpMethod.Post, rota, corpo)).ToServiceResult();

    public async Task<ServiceResult> PutAsync(string rota, object corpo) =>
        (await EnviarAsync(HttpMethod.Put, rota, corpo)).ToServiceResult();

    public async Task<ServiceResult> DeleteAsync(string rota) =>
        (await EnviarAsync(HttpMethod.Delete, rota)).ToServiceResult();

    public async Task<ServiceResult<T>> PostAsync<T>(string rota, object corpo) =>
        (await EnviarGenericoAsync<T>(HttpMethod.Post, rota, corpo)).ToServiceResult();

    private Uri Url(string rota) =>
        new(new Uri(_navigation.BaseUri), $"api/{rota.TrimStart('/')}");

    private async Task<ApiResult> EnviarAsync(HttpMethod metodo, string rota, object corpo = null)
    {
        using var requisicao = new HttpRequestMessage(metodo, Url(rota));
        if (corpo != null)
        {
            requisicao.Content = JsonContent.Create(corpo);
        }

        using var resposta = await _factory.CreateClient().SendAsync(requisicao);
        var mensagemErroHttp = $"Erro {(int)resposta.StatusCode} ao chamar a API.";
        if (!resposta.IsSuccessStatusCode && !EhJson(resposta))
        {
            return Falha(mensagemErroHttp);
        }

        var conteudo = await resposta.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(conteudo) || conteudo.Trim() == "null")
        {
            return Falha(resposta.IsSuccessStatusCode
                ? "A API retornou uma resposta vazia."
                : mensagemErroHttp);
        }

        try
        {
            using var documento = JsonDocument.Parse(conteudo);
            if (documento.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Falha("A API retornou uma resposta inválida.");
            }

            if (PossuiEnvelopeApiResult(documento.RootElement))
            {
                return JsonSerializer.Deserialize<ApiResult>(conteudo, JsonOptions)
                    ?? Falha("A API retornou uma resposta vazia.");
            }

            return Falha(ObterMensagemProblemDetails(documento.RootElement, mensagemErroHttp));
        }
        catch (JsonException)
        {
            return Falha("A API retornou uma resposta inválida.");
        }
    }

    private async Task<ApiResult<T>> EnviarGenericoAsync<T>(HttpMethod metodo, string rota, object corpo = null)
    {
        using var requisicao = new HttpRequestMessage(metodo, Url(rota));
        if (corpo != null)
        {
            requisicao.Content = JsonContent.Create(corpo);
        }

        using var resposta = await _factory.CreateClient().SendAsync(requisicao);
        var mensagemErroHttp = $"Erro {(int)resposta.StatusCode} ao chamar a API.";
        if (!resposta.IsSuccessStatusCode && !EhJson(resposta))
        {
            return Falha<T>(mensagemErroHttp);
        }

        var conteudo = await resposta.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(conteudo) || conteudo.Trim() == "null")
        {
            return Falha<T>(resposta.IsSuccessStatusCode
                ? "A API retornou uma resposta vazia."
                : mensagemErroHttp);
        }

        try
        {
            using var documento = JsonDocument.Parse(conteudo);
            if (documento.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Falha<T>("A API retornou uma resposta inválida.");
            }

            if (PossuiEnvelopeApiResult(documento.RootElement))
            {
                return JsonSerializer.Deserialize<ApiResult<T>>(conteudo, JsonOptions)
                    ?? Falha<T>("A API retornou uma resposta vazia.");
            }

            return Falha<T>(ObterMensagemProblemDetails(documento.RootElement, mensagemErroHttp));
        }
        catch (JsonException)
        {
            return Falha<T>("A API retornou uma resposta inválida.");
        }
    }

    private static ApiResult Falha(string mensagem) => new() { Success = false, Message = mensagem };

    private static ApiResult<T> Falha<T>(string mensagem) => new() { Success = false, Message = mensagem };

    private static bool PossuiEnvelopeApiResult(JsonElement elemento) =>
        elemento.EnumerateObject().Any(propriedade =>
            string.Equals(propriedade.Name, "success", StringComparison.OrdinalIgnoreCase));

    private static string ObterMensagemProblemDetails(JsonElement elemento, string mensagemPadrao)
    {
        try
        {
            var problema = elemento.Deserialize<ProblemDetails>(JsonOptions);
            var mensagem = problema?.Detail ?? problema?.Title;
            return string.IsNullOrWhiteSpace(mensagem) ? mensagemPadrao : mensagem;
        }
        catch (JsonException)
        {
            return mensagemPadrao;
        }
    }

    private static async Task<string> ObterMensagemErroAsync(HttpResponseMessage resposta)
    {
        var mensagemPadrao = $"Erro {(int)resposta.StatusCode} ao chamar a API.";
        if (!EhJson(resposta))
        {
            return mensagemPadrao;
        }

        var conteudo = await resposta.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(conteudo))
        {
            return mensagemPadrao;
        }

        try
        {
            using var documento = JsonDocument.Parse(conteudo);
            return documento.RootElement.ValueKind == JsonValueKind.Object
                ? ObterMensagemProblemDetails(documento.RootElement, mensagemPadrao)
                : mensagemPadrao;
        }
        catch (JsonException)
        {
            return mensagemPadrao;
        }
    }

    private static bool EhJson(HttpResponseMessage resposta) =>
        resposta.Content.Headers.ContentType?.MediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true;
}
