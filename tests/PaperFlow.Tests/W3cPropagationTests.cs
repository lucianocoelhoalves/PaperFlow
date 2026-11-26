using System.Collections.Specialized;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using PaperFlow.Services;
using Quartz;
using Quartz.Diagnostics;

namespace PaperFlow.Tests;

[Collection("OpenTelemetry")]
public class W3cPropagationTests
{
    [Fact]
    public async Task RequisicaoComTraceparentValido_DeveContinuarTraceIdEParentSpanId()
    {
        using var listener = CriarServidorActivityListener();
        await using var servidor = await TraceTestServer.CriarAsync();
        using var client = new HttpClient { BaseAddress = servidor.BaseAddress };
        var traceId = ActivityTraceId.CreateRandom().ToString();
        var spanId = ActivitySpanId.CreateRandom().ToString();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/trace");
        request.Headers.Add("traceparent", $"00-{traceId}-{spanId}-01");

        using var response = await client.SendAsync(request);
        var info = await LerInfoAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(traceId, info.TraceId);
        Assert.Equal(spanId, info.ParentSpanId);
        Assert.Contains(spanId, info.ParentId ?? string.Empty);
        Assert.False(string.IsNullOrWhiteSpace(info.SpanId));
        Assert.NotEqual(spanId, info.SpanId);
    }

    [Fact]
    public async Task RequisicaoSemTraceparent_DeveGerarRastreamentoValido()
    {
        using var listener = CriarServidorActivityListener();
        await using var servidor = await TraceTestServer.CriarAsync();
        using var client = new HttpClient { BaseAddress = servidor.BaseAddress };

        using var response = await client.GetAsync("/trace");
        var info = await LerInfoAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(32, info.TraceId?.Length ?? 0);
        Assert.Equal(16, info.SpanId?.Length ?? 0);
        Assert.True(
            string.IsNullOrEmpty(info.ParentSpanId),
            $"traceId={info.TraceId};spanId={info.SpanId};parentSpanId={info.ParentSpanId};parentId={info.ParentId}");
    }

    [Fact]
    public async Task RequisicaoComTraceparentInvalido_DeveGerarRastreamentoSemFalhar()
    {
        using var listener = CriarServidorActivityListener();
        await using var servidor = await TraceTestServer.CriarAsync();
        using var client = new HttpClient { BaseAddress = servidor.BaseAddress };
        using var request = new HttpRequestMessage(HttpMethod.Get, "/trace");
        request.Headers.Add("traceparent", "00-invalido-invalido-01");

        using var response = await client.SendAsync(request);
        var info = await LerInfoAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(32, info.TraceId?.Length ?? 0);
        Assert.Equal(16, info.SpanId?.Length ?? 0);
        Assert.True(
            string.IsNullOrEmpty(info.ParentSpanId),
            $"traceId={info.TraceId};spanId={info.SpanId};parentSpanId={info.ParentSpanId};parentId={info.ParentId}");
    }

    [Fact]
    public async Task HttpClientComActivityAtiva_DeveEnviarTraceparentW3C()
    {
        using var listener = CriarActivityListener();
        await using var servidor = await TraceTestServer.CriarAsync();
        using var client = new HttpClient { BaseAddress = servidor.BaseAddress };
        using var activity = new Activity("chamada-origem").Start();

        using var response = await client.GetAsync("/headers");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(ActivityContext.TryParse(servidor.UltimoTraceparent, null, out var contexto));
        Assert.Equal(activity.TraceId, contexto.TraceId);
        Assert.NotEqual(activity.SpanId, contexto.SpanId);
    }

    [Fact]
    public async Task ApiClientComActivityAtiva_DevePropagarTraceparentNaChamadaHttp()
    {
        using var listener = CriarActivityListener();
        await using var servidor = await TraceTestServer.CriarAsync();
        using var provider = CriarProviderPadrao();
        var baseUri = new Uri(servidor.BaseAddress.AbsoluteUri.TrimEnd('/') + "/");
        var api = new ApiClient(provider.GetRequiredService<IHttpClientFactory>(), new NavigationFalso(baseUri));
        using var activity = new Activity("chamada-origem").Start();

        var resposta = await api.GetAsync<TraceResposta>("headers");

        Assert.Equal(17, resposta.Valor);
        Assert.True(ActivityContext.TryParse(resposta.Traceparent, null, out var contexto));
        Assert.Equal(activity.TraceId, contexto.TraceId);
        Assert.NotEqual(activity.SpanId, contexto.SpanId);
    }

    [Fact]
    public async Task OperacaoAssincrona_DeveManterActivityCurrent()
    {
        using var activity = new Activity("operacao-assincrona").Start();
        var esperado = activity.Context;

        var observado = await OperacaoAssincronaAsync();

        Assert.Equal(esperado.TraceId, observado.TraceId);
        Assert.Equal(esperado.SpanId, observado.SpanId);
    }

    [Fact]
    public async Task Quartz4_AgendamentoDentroDeActivity_DeveGerarSpanComLinkW3C()
    {
        var spanConcluido = new TaskCompletionSource<Activity>(TaskCreationOptions.RunContinuationsAsynchronously);
        var execucaoConcluida = new TaskCompletionSource<Activity?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == QuartzInstrumentation.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStarted = activity =>
            {
                if (activity.OperationName == "Quartz.Job.Execute")
                {
                    spanConcluido.TrySetResult(activity);
                }
            }
        };
        ActivitySource.AddActivityListener(listener);

        var properties = new NameValueCollection
        {
            ["quartz.scheduler.instanceName"] = $"TraceTests-{Guid.NewGuid():N}",
            ["quartz.threadPool.type"] = "Quartz.Simpl.SimpleThreadPool, Quartz",
            ["quartz.threadPool.threadCount"] = "1",
            ["quartz.jobStore.type"] = "Quartz.Simpl.RAMJobStore, Quartz"
        };
        var scheduler = await QuartzSchedulerBuilder.Create()
            .UseProperties(properties)
            .BuildScheduler();
        await scheduler.Standby();

        try
        {
            var job = JobBuilder.Create<TraceCaptureJob>()
                .WithIdentity("captura-trace", "testes")
                .Build();
            var trigger = TriggerBuilder.Create()
                .WithIdentity("gatilho-trace", "testes")
                .StartNow()
                .Build();

            ActivityContext contextoAgendamento;
            using (var agendamento = new Activity("agendamento").Start())
            {
                contextoAgendamento = agendamento.Context;
                await scheduler.ScheduleJob(job, trigger);
            }

            TraceCaptureJob.OnExecute = activity =>
            {
                execucaoConcluida.TrySetResult(activity);
                return ValueTask.CompletedTask;
            };

            await scheduler.Start();

            var activityNoJob = await execucaoConcluida.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var span = await spanConcluido.Task.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.NotNull(activityNoJob);
            Assert.Equal(span.SpanId, activityNoJob.SpanId);
            Assert.Contains(
                span.Links,
                link => link.Context.TraceId == contextoAgendamento.TraceId
                    && link.Context.SpanId == contextoAgendamento.SpanId);
        }
        finally
        {
            TraceCaptureJob.OnExecute = null;
            await scheduler.Shutdown(false);
        }
    }

    private static ActivityListener CriarActivityListener() => new()
    {
        ShouldListenTo = _ => true,
        Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllDataAndRecorded
    };

    private static ActivityListener CriarServidorActivityListener() => new()
    {
        ShouldListenTo = source => source.Name == "Microsoft.AspNetCore"
            || source.Name.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal),
        Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllDataAndRecorded
    };

    private static ServiceProvider CriarProviderPadrao()
    {
        var servicos = new ServiceCollection();
        servicos.AddHttpClient();
        return servicos.BuildServiceProvider();
    }

    private static async Task<TraceInfo> LerInfoAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<TraceInfo>(
            new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("Resposta de trace vazia.");

    private static async Task<ActivityContext> OperacaoAssincronaAsync()
    {
        await Task.Yield();
        return (Activity.Current ?? throw new InvalidOperationException("Activity.Current perdido.")).Context;
    }

    private sealed record TraceInfo(
        string? TraceId,
        string? SpanId,
        string? ParentSpanId,
        string? ParentId);

    private sealed record TraceResposta(int Valor, string? Traceparent);

    private sealed class NavigationFalso : NavigationManager
    {
        public NavigationFalso(Uri baseUri) => Initialize(baseUri.ToString(), baseUri.ToString());
    }

    public sealed class TraceCaptureJob : IJob
    {
        public static Func<Activity?, ValueTask>? OnExecute { get; set; }

        public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
        {
            var callback = OnExecute;
            if (callback != null)
            {
                await callback(Activity.Current);
            }
        }
    }
}
