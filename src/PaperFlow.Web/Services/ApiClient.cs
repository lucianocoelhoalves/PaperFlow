using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;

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
    private readonly IHttpClientFactory _factory;
    private readonly NavigationManager _navigation;

    public ApiClient(IHttpClientFactory factory, NavigationManager navigation)
    {
        _factory = factory;
        _navigation = navigation;
    }

    public async Task<T> GetAsync<T>(string rota)
    {
        var resposta = await _factory.CreateClient().GetAsync(Url(rota));
        if (resposta.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return default;
        }

        resposta.EnsureSuccessStatusCode();
        return await resposta.Content.ReadFromJsonAsync<T>()
            ?? throw new InvalidOperationException("A API retornou uma resposta vazia.");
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

        var resposta = await _factory.CreateClient().SendAsync(requisicao);
        if (!resposta.IsSuccessStatusCode && !EhJson(resposta))
        {
            return new ApiResult
            {
                Success = false,
                Message = $"Erro {(int)resposta.StatusCode} ao chamar a API."
            };
        }

        return await resposta.Content.ReadFromJsonAsync<ApiResult>()
            ?? new ApiResult { Success = false, Message = "A API retornou uma resposta vazia." };
    }

    private async Task<ApiResult<T>> EnviarGenericoAsync<T>(HttpMethod metodo, string rota, object corpo = null)
    {
        using var requisicao = new HttpRequestMessage(metodo, Url(rota));
        if (corpo != null)
        {
            requisicao.Content = JsonContent.Create(corpo);
        }

        var resposta = await _factory.CreateClient().SendAsync(requisicao);
        if (!resposta.IsSuccessStatusCode && !EhJson(resposta))
        {
            return new ApiResult<T>
            {
                Success = false,
                Message = $"Erro {(int)resposta.StatusCode} ao chamar a API."
            };
        }

        return await resposta.Content.ReadFromJsonAsync<ApiResult<T>>()
            ?? new ApiResult<T> { Success = false, Message = "A API retornou uma resposta vazia." };
    }

    private static bool EhJson(HttpResponseMessage resposta) =>
        resposta.Content.Headers.ContentType?.MediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true;
}
