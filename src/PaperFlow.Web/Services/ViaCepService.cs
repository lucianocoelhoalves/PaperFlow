using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace PaperFlow.Services;

public enum ViaCepStatus
{
    Sucesso,
    NaoEncontrado,
    Indisponivel
}

public sealed record ViaCepResult(
    ViaCepStatus Status,
    string Logradouro = null,
    string Bairro = null,
    string Localidade = null,
    string Uf = null);

public interface IViaCepService
{
    Task<ViaCepResult> ConsultarAsync(string cep, CancellationToken cancellationToken = default);
}

public sealed class ViaCepService : IViaCepService
{
    private const string ChaveBaseUrl = "ViaCep:BaseUrl";
    private const string BaseUrlPadrao = "https://viacep.com.br/ws/";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly IHttpClientFactory _factory;
    private readonly IConfiguration _configuration;

    public ViaCepService(IHttpClientFactory factory, IConfiguration configuration)
    {
        _factory = factory;
        _configuration = configuration;
    }

    public async Task<ViaCepResult> ConsultarAsync(string cep, CancellationToken cancellationToken = default)
    {
        var digitos = new string((cep ?? string.Empty).Where(char.IsDigit).ToArray());
        if (digitos.Length != 8)
        {
            return new ViaCepResult(ViaCepStatus.Indisponivel);
        }

        var baseUrl = _configuration[ChaveBaseUrl];
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            baseUrl = BaseUrlPadrao;
        }

        if (!baseUrl.EndsWith('/'))
        {
            baseUrl += "/";
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);

        try
        {
            var resposta = await _factory.CreateClient().GetFromJsonAsync<ViaCepResponse>(
                $"{baseUrl}{digitos}/json/",
                timeout.Token);

            if (resposta == null || resposta.Erro)
            {
                return new ViaCepResult(ViaCepStatus.NaoEncontrado);
            }

            return new ViaCepResult(
                ViaCepStatus.Sucesso,
                resposta.Logradouro,
                resposta.Bairro,
                resposta.Localidade,
                resposta.Uf);
        }
        catch (HttpRequestException)
        {
            return new ViaCepResult(ViaCepStatus.Indisponivel);
        }
        catch (OperationCanceledException)
        {
            return new ViaCepResult(ViaCepStatus.Indisponivel);
        }
        catch (JsonException)
        {
            return new ViaCepResult(ViaCepStatus.Indisponivel);
        }
    }

    private sealed class ViaCepResponse
    {
        public string Logradouro { get; set; }
        public string Bairro { get; set; }
        public string Localidade { get; set; }
        public string Uf { get; set; }
        public bool Erro { get; set; }
    }
}
