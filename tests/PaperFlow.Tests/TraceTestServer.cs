using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace PaperFlow.Tests;

public sealed class TraceTestServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly DiagnosticObserver _observer;
    private readonly Estado _estado;

    private TraceTestServer(WebApplication app, DiagnosticObserver observer, Uri baseAddress, Estado estado)
    {
        _app = app;
        _observer = observer;
        _estado = estado;
        BaseAddress = baseAddress;
    }

    public Uri BaseAddress { get; }

    public string? UltimoTraceparent => _estado.UltimoTraceparent;

    public static async Task<TraceTestServer> CriarAsync()
    {
        var estado = new Estado();
        var observer = new DiagnosticObserver();
        var subscription = DiagnosticListener.AllListeners.Subscribe(observer);
        observer.Subscription = subscription;

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing"
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var app = builder.Build();
        app.MapGet("/trace", (HttpContext context) =>
        {
            var activity = Activity.Current ?? context.Features.Get<IHttpActivityFeature>()?.Activity;
            var parentSpanId = activity?.ParentSpanId;
            return Results.Json(new
            {
                traceId = activity?.TraceId.ToString(),
                spanId = activity?.SpanId.ToString(),
                parentSpanId = parentSpanId is { } id && id != default ? id.ToString() : null,
                parentId = activity?.ParentId
            });
        });
        app.MapGet("/headers", (HttpContext context) =>
        {
            estado.UltimoTraceparent = ObterTraceparent(context);
            return Results.Json(new { valor = 17, traceparent = estado.UltimoTraceparent });
        });
        app.MapGet("/api/headers", (HttpContext context) =>
        {
            estado.UltimoTraceparent = ObterTraceparent(context);
            return Results.Json(new { valor = 17, traceparent = estado.UltimoTraceparent });
        });
        app.MapGet("/ws/{cep}/json", (HttpContext context, string cep) =>
        {
            estado.UltimoTraceparent = ObterTraceparent(context);
            return Results.Json(new { erro = false, traceparent = estado.UltimoTraceparent });
        });

        await app.StartAsync();
        var server = app.Services.GetRequiredService<IServer>();
        var endereco = server.Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new TraceTestServer(app, observer, new Uri(endereco), estado);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        _observer.Dispose();
    }

    private static string? ObterTraceparent(HttpContext context) =>
        context.Request.Headers.TryGetValue("traceparent", out var valor)
            ? valor.ToString()
            : null;

    private sealed class Estado
    {
        public string? UltimoTraceparent { get; set; }
    }

    private sealed class DiagnosticObserver : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly List<IDisposable> _subscriptions = new();

        public IDisposable? Subscription { get; set; }

        public void OnNext(DiagnosticListener value)
        {
            if (value.Name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal))
            {
                _subscriptions.Add(value.Subscribe(this, _ => true));
            }
        }

        public void OnNext(KeyValuePair<string, object?> value)
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnCompleted()
        {
        }

        public void Dispose()
        {
            foreach (var subscription in _subscriptions)
            {
                subscription.Dispose();
            }

            Subscription?.Dispose();
        }
    }
}
