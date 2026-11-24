using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PaperFlow.Exceptions;

namespace PaperFlow.Tests;

public class GlobalExceptionHandlerTests
{
    [Fact]
    public async Task TryHandleAsync_ExcecaoNaoTratada_DeveRetornar500SemDetalhes()
    {
        var context = CriarContexto();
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

    [Fact]
    public async Task TryHandleAsync_ComActivity_DeveRegistrarExcecaoComContextoEstruturado()
    {
        using var activity = new Activity("teste").Start();
        var context = CriarContexto();
        context.Request.QueryString = new QueryString("?segredo=abc");

        var logger = new TestLogger<GlobalExceptionHandler>();
        var handler = new GlobalExceptionHandler(logger);
        var exception = new InvalidOperationException("senha-secreta");

        var handled = await handler.TryHandleAsync(context, exception, CancellationToken.None);

        Assert.True(handled);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Same(exception, entry.Exception);
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
        Assert.Equal("System.InvalidOperationException", entry.Values["ExceptionType"]);
        Assert.Equal("GET", entry.Values["RequestMethod"]);
        Assert.Equal("/api/teste", entry.Values["RequestPath"]);
        Assert.Equal(StatusCodes.Status500InternalServerError, entry.Values["StatusCode"]);
        Assert.Equal(activity.TraceId.ToString(), entry.Values["TraceId"]);
        Assert.Equal(activity.SpanId.ToString(), entry.Values["SpanId"]);
        Assert.Equal(context.TraceIdentifier, entry.Values["RequestTraceIdentifier"]);
        Assert.DoesNotContain("segredo", entry.Message);
        Assert.DoesNotContain("QueryString", entry.Values.Keys);
    }

    [Fact]
    public async Task TryHandleAsync_SemActivity_DeveUsarTraceIdentifierComoTraceId()
    {
        var context = CriarContexto();
        var logger = new TestLogger<GlobalExceptionHandler>();
        var handler = new GlobalExceptionHandler(logger);

        await handler.TryHandleAsync(
            context,
            new InvalidOperationException("falha"),
            CancellationToken.None);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(context.TraceIdentifier, entry.Values["TraceId"]);
        Assert.Null(entry.Values["SpanId"]);
    }

    private static DefaultHttpContext CriarContexto()
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = "/api/teste";
        context.Response.Body = new MemoryStream();
        return context;
    }
}
