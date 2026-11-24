using System.Diagnostics;
using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Quartz.Diagnostics;

namespace PaperFlow.Observability;

public static class OpenTelemetryServiceCollectionExtensions
{
    public const string ServiceName = "PaperFlow";
    public const string ConsoleExporterEnabledKey = "OpenTelemetry:ConsoleExporter:Enabled";

    private const string NpgsqlMeterName = "Npgsql";
    private const string ErrorTypeTagName = "error.type";

    private static readonly string[] QuartzMetricTagKeys =
    [
        ActivityTags.SchedulerName,
        ActivityTags.JobGroup,
        ActivityTags.TriggerGroup,
        ActivityTags.ExecutionGroup,
        ActivityTags.JobType,
        ActivityTags.JobResult,
        ActivityTags.FiringOrigin,
        ActivityTags.JobStoreOperation,
        ActivityTags.JobStoreLock,
        ActivityTags.JobStoreLockReason,
        ErrorTypeTagName
    ];

    public static IServiceCollection AddPaperFlowOpenTelemetry(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var consoleExporterEnabled = environment.IsDevelopment()
            && configuration.GetValue<bool>(ConsoleExporterEnabledKey);

        _ = NpgsqlExceptionSanitizer.Obter();
        _ = QuartzExceptionSanitizer.Obter();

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
                tracing.AddProcessor(new NpgsqlSensitiveDataProcessor())
                    .AddProcessor(new QuartzSensitiveDataProcessor())
                    .AddProcessor(new SmtpSensitiveDataProcessor())
                    .AddAspNetCoreInstrumentation(options =>
                    {
                        options.EnrichWithException = (activity, _) => RemoverDadosDeUrl(activity);
                        options.EnrichWithHttpResponse = (activity, _) => RemoverDadosDeUrl(activity);
                    })
                    .AddHttpClientInstrumentation(options =>
                    {
                        options.EnrichWithException = (activity, _) => RemoverDadosDeUrl(activity);
                        options.EnrichWithHttpResponseMessage = (activity, _) => RemoverDadosDeUrl(activity);
                    })
                    .AddNpgsql()
                    .AddSource(QuartzInstrumentation.ActivitySourceName)
                    .AddSource(SmtpInstrumentation.ActivitySourceName);

                if (consoleExporterEnabled)
                {
                    tracing.AddConsoleExporter();
                }
            })
            .WithMetrics(metrics =>
            {
                metrics.SetExemplarFilter(ExemplarFilterType.AlwaysOff)
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddNpgsqlInstrumentation()
                    .AddMeter(QuartzInstrumentation.MeterName)
                    .AddMeter(SmtpInstrumentation.MeterName)
                    .AddView(instrument =>
                    {
                        if (instrument.Meter.Name == NpgsqlMeterName)
                        {
                            return new MetricStreamConfiguration
                            {
                                TagKeys =
                                [
                                    "db.client.connection.state",
                                    "db.system.name",
                                    "server.address",
                                    "server.port"
                                ]
                            };
                        }

                        if (instrument.Meter.Name == QuartzInstrumentation.MeterName)
                        {
                            return new MetricStreamConfiguration
                            {
                                TagKeys = QuartzMetricTagKeys
                            };
                        }

                        if (instrument.Meter.Name == SmtpInstrumentation.MeterName)
                        {
                            return new MetricStreamConfiguration
                            {
                                TagKeys = SmtpInstrumentation.AllowedTagKeys
                            };
                        }

                        return null;
                    });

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
