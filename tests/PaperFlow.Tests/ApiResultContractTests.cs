using System.Text.Json;
using System.Text.Json.Serialization;
using PaperFlow.Services;

namespace PaperFlow.Tests;

public class ApiResultContractTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    [Fact]
    public void ToApiResult_DevePreservarSucessoMensagemEErros()
    {
        var erros = new Dictionary<string, string[]>
        {
            ["Nome"] = new[] { "Informe o nome." }
        };
        var resultado = ServiceResult.Fail("Revise os campos.", erros);

        var api = resultado.ToApiResult();

        Assert.False(api.Success);
        Assert.Equal("Revise os campos.", api.Message);
        Assert.Same(erros, api.Errors);
    }

    [Fact]
    public void ToApiResultGenerico_DevePreservarValorMensagemEErros()
    {
        var erros = new Dictionary<string, string[]>
        {
            ["Valor"] = new[] { "Valor inválido." }
        };
        var resultado = ServiceResult<int>.Fail("Falha.", erros);

        var api = resultado.ToApiResult();

        Assert.False(api.Success);
        Assert.Equal("Falha.", api.Message);
        Assert.Same(erros, api.Errors);
        Assert.Equal(0, api.Value);
    }

    [Fact]
    public void ToServiceResult_DevePreservarEnvelopeDoApiResult()
    {
        var erros = new Dictionary<string, string[]>
        {
            ["Campo"] = new[] { "Erro da API." }
        };
        var api = new ApiResult
        {
            Success = false,
            Message = "Falha da API.",
            Errors = erros
        };

        var resultado = api.ToServiceResult();

        Assert.False(resultado.Success);
        Assert.Equal("Falha da API.", resultado.Message);
        Assert.Same(erros, resultado.Errors);
    }

    [Fact]
    public void ToServiceResultGenerico_DevePreservarValorDoApiResult()
    {
        var api = new ApiResult<string>
        {
            Success = true,
            Message = "OK.",
            Value = "valor",
            Errors = new Dictionary<string, string[]>()
        };

        var resultado = api.ToServiceResult();

        Assert.True(resultado.Success);
        Assert.Equal("OK.", resultado.Message);
        Assert.Equal("valor", resultado.Value);
        Assert.Empty(resultado.Errors);
    }

    [Fact]
    public void ApiResult_DeveSerializarCamelCaseESuprimirMensagemNula()
    {
        var api = new ApiResult
        {
            Success = true,
            Message = null!,
            Errors = new Dictionary<string, string[]>()
        };

        using var documento = JsonDocument.Parse(JsonSerializer.Serialize(api, JsonOptions));
        var raiz = documento.RootElement;

        Assert.Equal(
            new[] { "errors", "success" },
            raiz.EnumerateObject().Select(propriedade => propriedade.Name).OrderBy(nome => nome));
        Assert.True(raiz.GetProperty("success").GetBoolean());
        Assert.Empty(raiz.GetProperty("errors").EnumerateObject());
    }

    [Fact]
    public void ApiResultGenerico_DeveSuprimirValueNuloEManterChavesDeErrosExatas()
    {
        var api = new ApiResult<string>
        {
            Success = false,
            Message = "Falha.",
            Value = null!,
            Errors = new Dictionary<string, string[]>
            {
                ["idPedido"] = new[] { "Pedido obrigatório." }
            }
        };

        using var documento = JsonDocument.Parse(JsonSerializer.Serialize(api, JsonOptions));
        var raiz = documento.RootElement;

        Assert.False(raiz.TryGetProperty("value", out _));
        Assert.Equal("Falha.", raiz.GetProperty("message").GetString());
        var erro = Assert.Single(raiz.GetProperty("errors").EnumerateObject());
        Assert.Equal("idPedido", erro.Name);
        Assert.Equal("Pedido obrigatório.", Assert.Single(erro.Value.EnumerateArray()).GetString());
    }
}
