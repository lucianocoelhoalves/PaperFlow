using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using PaperFlow.Observability;

namespace PaperFlow.Exceptions;

public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
    {
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var activity = Activity.Current;
        var traceId = activity?.TraceId.ToString() ?? httpContext.TraceIdentifier;
        var spanId = activity?.SpanId.ToString();

        activity?.SetStatus(ActivityStatusCode.Error);

        var campos = ExceptionLogging.ObterCampos(exception);

        _logger.LogError(
            "Exceção não tratada. Tipo={ExceptionType}; DatabaseExceptionType={DatabaseExceptionType}; SqlState={SqlState}; Metodo={RequestMethod}; Path={RequestPath}; StatusCode={StatusCode}; TraceId={TraceId}; SpanId={SpanId}; RequestTraceIdentifier={RequestTraceIdentifier}",
            campos.ExceptionType,
            campos.DatabaseExceptionType,
            campos.SqlState,
            httpContext.Request.Method,
            httpContext.Request.Path.Value,
            StatusCodes.Status500InternalServerError,
            traceId,
            spanId,
            httpContext.TraceIdentifier);

        if (httpContext.Response.HasStarted)
        {
            return false;
        }

        httpContext.Response.Clear();
        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;

        var problemDetails = new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "Erro interno do servidor",
            Detail = "Ocorreu um erro inesperado. Tente novamente mais tarde."
        };

        await httpContext.Response.WriteAsJsonAsync(
            problemDetails,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken);

        return true;
    }
}
