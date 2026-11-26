using System.Collections.Specialized;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using PaperFlow.Observability;
using Quartz;
using Quartz.Diagnostics;

namespace PaperFlow.Tests;

[Collection("OpenTelemetry")]
public class QuartzOpenTelemetryTests
{
    private const string Segredo = "senha-segredo-quartz";

    [Fact]
    public async Task Quartz_DeveCapturarTelemetriaNativaSemIdentificadoresIndividuais()
    {
        var marcador = $"captura-{Guid.NewGuid():N}";
        var builder = CriarBuilder();
        var coletores = AdicionarColetores(builder);
        using var provider = builder.Services.BuildServiceProvider();
        var tracerProvider = provider.GetRequiredService<TracerProvider>();
        _ = provider.GetRequiredService<MeterProvider>();
        var scheduler = await CriarSchedulerAsync(marcador);

        try
        {
            var job = JobBuilder.Create<TelemetriaJob>()
                .WithIdentity(marcador, "paperflow-testes")
                .Build();
            var trigger = TriggerBuilder.Create()
                .WithIdentity($"{marcador}-trigger", "paperflow-testes")
                .StartNow()
                .Build();
            var execucaoConcluida = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            TelemetriaJob.OnExecute = () =>
            {
                execucaoConcluida.TrySetResult();
                return ValueTask.CompletedTask;
            };

            ActivityContext contextoAgendamento;
            using (var agendamento = new Activity("agendamento-quartz").Start())
            {
                contextoAgendamento = agendamento.Context;
                await scheduler.ScheduleJob(job, trigger);
            }

            await scheduler.Start();
            await execucaoConcluida.Task.WaitAsync(TimeSpan.FromSeconds(10));

            var limite = DateTime.UtcNow.AddSeconds(1);
            while (DateTime.UtcNow < limite)
            {
                Assert.True(tracerProvider.ForceFlush());
                coletores.Metricas.Limpar();
                Assert.True(coletores.Reader.Collect(10_000));

                var pronto = coletores.Spans.Spans.Any(span =>
                        span.Source.Name == QuartzInstrumentation.ActivitySourceName
                        && span.OperationName == Quartz.Diagnostics.OperationName.Job.Execute)
                    && coletores.Metricas.Nomes.Contains(
                        QuartzInstrumentation.Instruments.JobExecutionDuration);

                if (pronto)
                {
                    break;
                }

                await Task.Delay(20);
            }

            var execucoes = coletores.Spans.Spans
                .Where(span =>
                    span.Source.Name == QuartzInstrumentation.ActivitySourceName
                    && span.OperationName == Quartz.Diagnostics.OperationName.Job.Execute)
                .ToArray();

            var span = Assert.Single(execucoes);
            Assert.Equal(default(ActivitySpanId), span.ParentSpanId);
            Assert.Contains(
                span.Links,
                link => link.Context.TraceId == contextoAgendamento.TraceId
                    && link.Context.SpanId == contextoAgendamento.SpanId);
            Assert.Equal("paperflow-testes", ObterTag(span, ActivityTags.JobGroup)?.ToString());
            Assert.Equal("succeeded", ObterTag(span, ActivityTags.JobResult)?.ToString());
            Assert.False(TemTag(span, ActivityTags.JobName));
            Assert.False(TemTag(span, ActivityTags.TriggerName));
            Assert.False(TemTag(span, ActivityTags.SchedulerId));
            Assert.False(TemTag(span, ActivityTags.FireInstanceId));
            Assert.False(TemTag(span, ActivityTags.ScheduledFireTime));
            Assert.DoesNotContain(span.TagObjects, tag => ContemMarcador(tag.Value, marcador));
            Assert.Equal(string.Empty, span.StatusDescription ?? string.Empty);

            Assert.Contains(
                coletores.Metricas.Nomes,
                nome => nome == QuartzInstrumentation.Instruments.JobExecutionDuration);
            Assert.Single(
                coletores.Metricas.Nomes,
                nome => nome == QuartzInstrumentation.Instruments.JobExecutionDuration);
            Assert.Contains(
                coletores.Metricas.Pontos,
                ponto => ponto.ContainsKey(ActivityTags.SchedulerName));
            Assert.DoesNotContain(
                coletores.Metricas.Pontos,
                ponto => ponto.ContainsKey(ActivityTags.JobName)
                    || ponto.ContainsKey(ActivityTags.TriggerName)
                    || ponto.ContainsKey(ActivityTags.SchedulerId)
                    || ponto.ContainsKey(ActivityTags.FireInstanceId));
            Assert.DoesNotContain(
                coletores.Metricas.Pontos,
                ponto => ponto.Values.Any(valor => ContemMarcador(valor, marcador)));
        }
        finally
        {
            TelemetriaJob.OnExecute = null;
            await scheduler.Shutdown(false);
        }
    }

    [Fact]
    public void Quartz_DeveSanitizarEventosDeExcecaoEStatus()
    {
        var builder = CriarBuilder();
        var coletores = AdicionarColetores(builder);
        using var provider = builder.Services.BuildServiceProvider();
        var tracerProvider = provider.GetRequiredService<TracerProvider>();
        using var source = new ActivitySource(QuartzInstrumentation.ActivitySourceName);

        using (var atividade = source.StartActivity("quartz-excecao"))
        {
            Assert.NotNull(atividade);
            atividade.SetStatus(ActivityStatusCode.Error, Segredo);
            atividade.AddException(
                new InvalidOperationException(Segredo),
                new TagList
                {
                    { "exception.message", Segredo },
                    { "consulta", Segredo }
                });
        }

        Assert.True(tracerProvider.ForceFlush());
        var span = coletores.Spans.Spans.Single(item =>
            item.Source.Name == QuartzInstrumentation.ActivitySourceName);

        Assert.Equal(string.Empty, span.StatusDescription ?? string.Empty);

        var evento = Assert.Single(span.Events, item => item.Name == "exception");
        Assert.Equal("quartz error", evento.Tags.Single(tag => tag.Key == "exception.message").Value?.ToString());
        Assert.Equal(
            string.Empty,
            evento.Tags.Single(tag => tag.Key == "exception.stacktrace").Value?.ToString());
        Assert.Equal(
            "System.InvalidOperationException",
            evento.Tags.Single(tag => tag.Key == "exception.type").Value?.ToString());
        Assert.DoesNotContain(evento.Tags, tag => ContemSegredo(tag.Key) || ContemSegredo(tag.Value));
        Assert.DoesNotContain(evento.Tags, tag => tag.Key is "consulta" or "db.query.text");
    }

    private static WebApplicationBuilder CriarBuilder()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing"
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [OpenTelemetryServiceCollectionExtensions.ConsoleExporterEnabledKey] = "false"
        });
        builder.Logging.ClearProviders();
        builder.Services.AddPaperFlowOpenTelemetry(builder.Configuration, builder.Environment);
        return builder;
    }

    private static Coletores AdicionarColetores(WebApplicationBuilder builder)
    {
        var spans = new QuartzSpanCaptureProcessor();
        var metricas = new QuartzMetricCaptureExporter();
        var reader = new BaseExportingMetricReader(metricas);

        builder.Services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddProcessor(spans))
            .WithMetrics(metrics => metrics.AddReader(reader));

        return new Coletores(spans, metricas, reader);
    }

    private static async Task<IScheduler> CriarSchedulerAsync(string instanceId)
    {
        var properties = new NameValueCollection
        {
            ["quartz.scheduler.instanceName"] = "PaperFlow-Quartz-Testes",
            ["quartz.scheduler.instanceId"] = instanceId,
            ["quartz.threadPool.type"] = "Quartz.Simpl.SimpleThreadPool, Quartz",
            ["quartz.threadPool.threadCount"] = "1",
            ["quartz.jobStore.type"] = "Quartz.Simpl.RAMJobStore, Quartz"
        };

        var scheduler = await QuartzSchedulerBuilder.Create()
            .UseProperties(properties)
            .BuildScheduler();
        await scheduler.Standby();
        return scheduler;
    }

    private static object? ObterTag(Activity activity, string nome) => activity.GetTagItem(nome);

    private static bool TemTag(Activity activity, string nome) =>
        activity.TagObjects.Any(tag => tag.Key == nome);

    private static bool ContemMarcador(object? valor, string marcador) =>
        valor?.ToString() is { } texto
        && texto.Contains(marcador, StringComparison.OrdinalIgnoreCase);

    private static bool ContemSegredo(object? valor) =>
        valor?.ToString() is { } texto
        && texto.Contains(Segredo, StringComparison.OrdinalIgnoreCase);

    private sealed record Coletores(
        QuartzSpanCaptureProcessor Spans,
        QuartzMetricCaptureExporter Metricas,
        BaseExportingMetricReader Reader);

    private sealed class QuartzSpanCaptureProcessor : BaseProcessor<Activity>
    {
        private readonly List<Activity> _spans = new();

        public IReadOnlyList<Activity> Spans
        {
            get
            {
                lock (_spans)
                {
                    return _spans.ToArray();
                }
            }
        }

        public override void OnEnd(Activity data)
        {
            lock (_spans)
            {
                _spans.Add(data);
            }
        }
    }

    private sealed class QuartzMetricCaptureExporter : BaseExporter<Metric>
    {
        public List<string> Nomes { get; } = new();

        public List<Dictionary<string, object?>> Pontos { get; } = new();

        public void Limpar()
        {
            Nomes.Clear();
            Pontos.Clear();
        }

        public override ExportResult Export(in Batch<Metric> batch)
        {
            foreach (var metric in batch)
            {
                Nomes.Add(metric.Name);

                foreach (var ponto in metric.GetMetricPoints())
                {
                    var tags = new Dictionary<string, object?>();
                    foreach (var tag in ponto.Tags)
                    {
                        tags[tag.Key] = tag.Value;
                    }

                    Pontos.Add(tags);
                }
            }

            return ExportResult.Success;
        }
    }

    public sealed class TelemetriaJob : IJob
    {
        public static Func<ValueTask>? OnExecute { get; set; }

        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken) =>
            OnExecute?.Invoke() ?? ValueTask.CompletedTask;
    }
}
