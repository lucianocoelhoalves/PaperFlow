using System.Diagnostics;
using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace PaperFlow.Observability;

public static class OpenTelemetryServiceCollectionExtensions
{
    public const string ServiceName = "PaperFlow";
    public const string ConsoleExporterEnabledKey = "OpenTelemetry:ConsoleExporter:Enabled";

    public static IServiceCollection AddPaperFlowOpenTelemetry(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var consoleExporterEnabled = environment.IsDevelopment()
            && configuration.GetValue<bool>(ConsoleExporterEnabledKey);

        services.AddOpenTelemetry()
            .ConfigureResource(resource =>
            {
                resource.AddService(ServiceName, serviceVersion: ObterVersao());

                if (!string.IsNullOrWhiteSpace(environment.EnvironmentName))
                {
                    resource.AddAttributes(new Dictionary<string, object>
                    {
                        ["deployment.environment.name"] = environment.EnvironmentName
                    });
                }
            })
            .WithTracing(tracing =>
            {
                tracing.AddAspNetCoreInstrumentation(options =>
                    {
                        options.EnrichWithException = (activity, _) => RemoverDadosDeUrl(activity);
                        options.EnrichWithHttpResponse = (activity, _) => RemoverDadosDeUrl(activity);
                    })
                    .AddHttpClientInstrumentation(options =>
                    {
                        options.EnrichWithException = (activity, _) => RemoverDadosDeUrl(activity);
                        options.EnrichWithHttpResponseMessage = (activity, _) => RemoverDadosDeUrl(activity);
                    });

                if (consoleExporterEnabled)
                {
                    tracing.AddConsoleExporter();
                }
            })
            .WithMetrics(metrics =>
            {
                metrics.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation();

                if (consoleExporterEnabled)
                {
                    metrics.AddConsoleExporter();
                }
            });

        return services;
    }

    private static string ObterVersao()
    {
        var versao = typeof(OpenTelemetryServiceCollectionExtensions).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        if (string.IsNullOrWhiteSpace(versao))
        {
            return null;
        }

        var indiceMetadados = versao.IndexOf('+');
        return indiceMetadados >= 0 ? versao[..indiceMetadados] : versao;
    }

    private static void RemoverDadosDeUrl(Activity activity)
    {
        activity.SetTag("url.full", null);
        activity.SetTag("url.query", null);
        activity.SetTag("url.path", null);
        activity.SetTag("http.url", null);
        activity.SetTag("http.target", null);
    }
}
