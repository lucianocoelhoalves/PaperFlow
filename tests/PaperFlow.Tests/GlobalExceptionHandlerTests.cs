using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using PaperFlow.Exceptions;

namespace PaperFlow.Tests;

public class GlobalExceptionHandlerTests
{
    [Fact]
    public async Task TryHandleAsync_ExcecaoNaoTratada_DeveRetornar500SemDetalhes()
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = "/api/teste";
        context.Response.Body = new MemoryStream();

        var handler = new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance);

        var handled = await handler.TryHandleAsync(
            context,
            new InvalidOperationException("senha-secreta"),
            CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        Assert.StartsWith("application/problem+json", context.Response.ContentType);

        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);
        var body = await reader.ReadToEndAsync();

        Assert.Contains("500", body);
        Assert.DoesNotContain("senha-secreta", body);
        Assert.DoesNotContain("InvalidOperationException", body);
    }
}
