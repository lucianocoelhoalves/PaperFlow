using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using PaperFlow.Observability;

namespace PaperFlow.Tests;

[Collection("OpenTelemetry")]
public class OpenTelemetryTests
{
    private const string ConnectionStringSegredo =
        "Host=127.0.0.1;Port=1;Username=usuario_segredo;Password=senha_segreda;Database=db_segredo;Timeout=1;Pooling=false";

    private const string ConnectionStringPoolSegredo =
        "Host=127.0.0.1;Port=1;Username=usuario_segredo;Password=senha_segreda;Database=db_segredo;Timeout=1";

    private const string SqlSensivel =
        "SELECT * FROM clientes WHERE email='victim@example.com' AND senha='senha_segredo'";

    [Fact]
    public void Registro_DeveRegistrarProvidersDeTracesEMetrics()
    {
        var builder = CriarBuilder("Testing", consoleExporterEnabled: false);

        using var provider = builder.Services.BuildServiceProvider();

        Assert.NotNull(provider.GetService<TracerProvider>());
        Assert.NotNull(provider.GetService<MeterProvider>());
    }

    [Fact]
    public async Task RequisicaoDeEntrada_DeveGerarSpanHttpComRotaESemDadosSensiveis()
    {
        var builder = CriarBuilder("Testing", consoleExporterEnabled: false);
        var coletores = AdicionarColetores(builder);
        await using var app = await IniciarAppAsync(builder);
        using var client = new HttpClient { BaseAddress = ObterBaseAddress(app) };
        using var chamador = new Activity("chamador");
        chamador.ActivityTraceFlags = ActivityTraceFlags.Recorded;
        chamador.Start();

        using var response = await client.GetAsync("/teste/42?token=segredo");
        var info = await response.Content.ReadFromJsonAsync<TraceInfoResposta>();
        Assert.True(app.Services.GetRequiredService<TracerProvider>().ForceFlush());
        var span = await EsperarSpanAsync(coletores.Spans, item =>
            item.OperationName == "Microsoft.AspNetCore.Hosting.HttpRequestIn");

        Assert.True(span is not null, DescreverSpans(coletores.Spans.Spans));
        Assert.Equal("GET", ObterTag(span, "http.request.method")?.ToString());
        Assert.Equal("200", ObterTag(span, "http.response.status_code")?.ToString());
        Assert.Equal("/teste/{id}", ObterTag(span, "http.route")?.ToString());
        Assert.Equal(info?.TraceId, span.TraceId.ToString());
        Assert.Equal(info?.SpanId, span.SpanId.ToString());
        Assert.False(TemTag(span, "url.full"));
        Assert.False(TemTag(span, "url.query"));
        Assert.False(TemTag(span, "url.path"));
        Assert.DoesNotContain(span.TagObjects, tag =>
            tag.Value?.ToString()?.Contains("segredo", StringComparison.OrdinalIgnoreCase) == true);
    }

    [Fact]
    public async Task ChamadaHttpDeSaida_DeveGerarSpanComContinuidadeW3CESemUrlCompleta()
    {
        await using var alvo = await TraceTestServer.CriarAsync();
        var builder = CriarBuilder("Testing", consoleExporterEnabled: false);
        var coletores = AdicionarColetores(builder);
        await using var app = await IniciarAppAsync(builder);
        var client = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient();

        using var response = await client.GetAsync(new Uri(alvo.BaseAddress, "/headers?token=segredo"));
        Assert.True(app.Services.GetRequiredService<TracerProvider>().ForceFlush());
        var clienteSpan = await EsperarSpanAsync(coletores.Spans, item =>
            item.OperationName == "System.Net.Http.HttpRequestOut"
            && ObterTag(item, "server.address")?.ToString() == alvo.BaseAddress.Host);
        var servidorSpan = await EsperarSpanAsync(coletores.Spans, item =>
            item.OperationName == "Microsoft.AspNetCore.Hosting.HttpRequestIn"
            && ObterTag(item, "http.route")?.ToString() == "/headers");

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.True(clienteSpan is not null, DescreverSpans(coletores.Spans.Spans));
        Assert.True(servidorSpan is not null, DescreverSpans(coletores.Spans.Spans));
        Assert.Equal("GET", ObterTag(clienteSpan, "http.request.method")?.ToString());
        Assert.Equal("200", ObterTag(clienteSpan, "http.response.status_code")?.ToString());
        Assert.Equal(clienteSpan.TraceId, servidorSpan.TraceId);
        Assert.Equal(clienteSpan.SpanId, servidorSpan.ParentSpanId);
        Assert.True(ActivityContext.TryParse(alvo.UltimoTraceparent, null, out var contexto));
        Assert.Equal(clienteSpan.TraceId, contexto.TraceId);
        Assert.Equal(clienteSpan.SpanId, contexto.SpanId);
        Assert.True(contexto.TraceFlags.HasFlag(ActivityTraceFlags.Recorded));
        Assert.False(TemTag(clienteSpan, "url.full"));
        Assert.False(TemTag(clienteSpan, "url.query"));
        Assert.False(TemTag(clienteSpan, "url.path"));
        Assert.False(TemTag(clienteSpan, "http.url"));
        Assert.False(TemTag(clienteSpan, "http.target"));
        Assert.DoesNotContain(clienteSpan.TagObjects, tag =>
            tag.Value?.ToString()?.Contains("segredo", StringComparison.OrdinalIgnoreCase) == true);
    }

    [Fact]
    public async Task Runtime_DeveColetarMetricasNativasDoDotnet()
    {
        var builder = CriarBuilder("Testing", consoleExporterEnabled: false);
        var coletores = AdicionarColetores(builder);
        await using var app = await IniciarAppAsync(builder);

        try
        {
            throw new InvalidOperationException("excecao-de-teste");
        }
        catch (InvalidOperationException)
        {
        }

        coletores.Metricas.Nomes.Clear();
        Assert.True(coletores.Reader.Collect(10_000));
        var nomes = coletores.Metricas.Nomes.ToArray();

        Assert.True(nomes.Any(nome => nome.StartsWith("dotnet.", StringComparison.Ordinal)), string.Join(", ", nomes));
        Assert.True(nomes.Any(nome => nome.Contains("gc", StringComparison.OrdinalIgnoreCase)), string.Join(", ", nomes));
        Assert.True(nomes.Any(nome => nome.Contains("thread", StringComparison.OrdinalIgnoreCase)), string.Join(", ", nomes));
        Assert.True(nomes.Any(nome => nome.Contains("exception", StringComparison.OrdinalIgnoreCase)), string.Join(", ", nomes));
    }

    [Fact]
    public void Npgsql_DevePermitirApenasTagsTecnicasESanitizarEventosDeExcecao()
    {
        var builder = CriarBuilder("Testing", consoleExporterEnabled: false);
        var coletores = AdicionarColetores(builder);
        using var provider = builder.Services.BuildServiceProvider();
        var tracerProvider = provider.GetRequiredService<TracerProvider>();
        using var source = new ActivitySource("Npgsql", "10.0.3");

        using (var atividade = source.StartActivity(SqlSensivel, ActivityKind.Client))
        {
            Assert.NotNull(atividade);
            atividade.SetTag("db.system.name", "postgresql");
            atividade.SetTag("server.address", "127.0.0.1");
            atividade.SetTag("server.port", 1);
            atividade.SetTag("db.npgsql.connection_id", 42);
            atividade.SetTag("db.npgsql.prepared", false);
            atividade.SetTag("db.npgsql.rows", 7);
            atividade.SetTag("db.operation.name", "SELECT");
            atividade.SetTag("error.type", "23505");
            atividade.SetTag("db.response.status_code", "23505");
            atividade.SetTag("db.query.text", SqlSensivel);
            atividade.SetTag("db.stored_procedure.name", "sp_segredo");
            atividade.SetTag("db.collection.name", "clientes_segredo");
            atividade.SetTag("db.namespace", "db_segredo");
            atividade.SetTag("db.npgsql.data_source", ConnectionStringSegredo);
            atividade.SetTag("senha_tag", "senha_segredo");
            atividade.SetStatus(ActivityStatusCode.Error, SqlSensivel);
            atividade.AddException(
                new PostgresException("senha_segredo", "ERROR", "ERROR", "23505"),
                new TagList
                {
                    { "exception.message", "senha_segredo" },
                    { "db.query.text", SqlSensivel },
                    { "consulta", SqlSensivel }
                });
        }

        Assert.True(tracerProvider.ForceFlush());
        var span = coletores.Spans.Spans.FirstOrDefault(item =>
            item.Source.Name == "Npgsql");

        Assert.True(span is not null, DescreverSpans(coletores.Spans.Spans));
        Assert.Equal("postgresql", span.DisplayName);
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Equal(string.Empty, span.StatusDescription ?? string.Empty);
        Assert.Equal("postgresql", ObterTag(span, "db.system.name")?.ToString());
        Assert.Equal("127.0.0.1", ObterTag(span, "server.address")?.ToString());
        Assert.Equal("1", ObterTag(span, "server.port")?.ToString());
        Assert.False(TemTag(span, "db.npgsql.connection_id"));
        Assert.Equal("False", ObterTag(span, "db.npgsql.prepared")?.ToString());
        Assert.Equal("7", ObterTag(span, "db.npgsql.rows")?.ToString());
        Assert.Equal("SELECT", ObterTag(span, "db.operation.name")?.ToString());
        Assert.Equal("23505", ObterTag(span, "error.type")?.ToString());
        Assert.Equal("23505", ObterTag(span, "db.response.status_code")?.ToString());
        Assert.False(TemTag(span, "db.query.text"));
        Assert.False(TemTag(span, "db.stored_procedure.name"));
        Assert.False(TemTag(span, "db.collection.name"));
        Assert.False(TemTag(span, "db.namespace"));
        Assert.False(TemTag(span, "db.npgsql.data_source"));
        Assert.False(TemTag(span, "senha_tag"));
        Assert.DoesNotContain(span.TagObjects, tag => ContemSegredo(tag.Key) || ContemSegredo(tag.Value));
        Assert.DoesNotContain(span.Events, evento =>
            evento.Tags.Any(tag => ContemSegredo(tag.Key) || ContemSegredo(tag.Value)));
        Assert.DoesNotContain(span.Events, evento =>
            evento.Tags.Any(tag => tag.Key is "consulta" or "db.query.text"));
        Assert.DoesNotContain(span.Links, link =>
            link.Tags?.Any(tag => ContemSegredo(tag.Key) || ContemSegredo(tag.Value)) == true);
        Assert.Contains(span.Events, evento =>
            evento.Name == "exception"
            && evento.Tags.Any(tag =>
                tag.Key == "exception.message" && tag.Value?.ToString() == "database error")
            && evento.Tags.Any(tag =>
                tag.Key == "exception.stacktrace" && string.IsNullOrEmpty(tag.Value?.ToString()))
            && evento.Tags.Any(tag =>
                tag.Key == "exception.type" && tag.Value?.ToString() == "Npgsql.PostgresException"));
    }

    [Fact]
    public async Task Npgsql_DeveGerarSpanDeConexaoComContinuidadeW3CESemDadosSensiveis()
    {
        var builder = CriarBuilder("Testing", consoleExporterEnabled: false);
        var coletores = AdicionarColetores(builder);
        using var provider = builder.Services.BuildServiceProvider();
        _ = provider.GetRequiredService<TracerProvider>();
        using var pai = new Activity("pai-npgsql");
        pai.ActivityTraceFlags = ActivityTraceFlags.Recorded;
        pai.Start();
        using var conexao = new NpgsqlConnection(ConnectionStringSegredo);

        await Assert.ThrowsAnyAsync<Exception>(() => conexao.OpenAsync());

        var span = coletores.Spans.Spans.FirstOrDefault(item =>
            item.Source.Name == "Npgsql");

        Assert.True(span is not null, DescreverSpans(coletores.Spans.Spans));
        Assert.Equal(pai.TraceId, span.TraceId);
        Assert.Equal(pai.SpanId, span.ParentSpanId);
        Assert.Equal("postgresql", span.DisplayName);
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Equal(string.Empty, span.StatusDescription ?? string.Empty);
        Assert.DoesNotContain(span.TagObjects, tag => ContemSegredo(tag.Key) || ContemSegredo(tag.Value));
        Assert.DoesNotContain(span.Events, evento =>
            evento.Tags.Any(tag => ContemSegredo(tag.Key) || ContemSegredo(tag.Value)));
        Assert.DoesNotContain(span.Links, link =>
            link.Tags?.Any(tag => ContemSegredo(tag.Key) || ContemSegredo(tag.Value)) == true);
    }

    [Fact]
    public void Npgsql_DeveColetarMetricasNativasSemNomeDoPoolSensivel()
    {
        var builder = CriarBuilder("Testing", consoleExporterEnabled: false);
        var coletores = AdicionarColetores(builder);
        using var provider = builder.Services.BuildServiceProvider();
        _ = provider.GetRequiredService<MeterProvider>();
        using var dataSource = NpgsqlDataSource.Create(ConnectionStringPoolSegredo);

        Assert.True(coletores.Reader.Collect(10_000));

        var nomes = coletores.Metricas.Nomes.ToArray();
        Assert.Contains("db.client.connection.count", nomes);
        Assert.Contains("db.client.connection.max", nomes);
        Assert.NotEmpty(coletores.Metricas.Pontos);
        Assert.DoesNotContain(coletores.Metricas.Pontos, ponto =>
            ponto.ContainsKey("db.client.connection.pool.name"));
        Assert.DoesNotContain(coletores.Metricas.Pontos, ponto =>
            ponto.Keys.Any(ContemSegredo) || ponto.Values.Any(ContemSegredo));
    }

    [Fact]
    public void Metricas_ComFiltroDeExemplaresHabilitadoPorAmbiente_NaoDevemColetarExemplares()
    {
        const string variavel = "OTEL_METRICS_EXEMPLAR_FILTER";
        var original = Environment.GetEnvironmentVariable(variavel);
        Environment.SetEnvironmentVariable(variavel, "trace_based");

        try
        {
            var builder = CriarBuilder("Testing", consoleExporterEnabled: false);
            var coletores = AdicionarColetores(builder);
            using var provider = builder.Services.BuildServiceProvider();
            _ = provider.GetRequiredService<MeterProvider>();

            using var meter = new Meter("Npgsql");
            var contador = meter.CreateCounter<long>("teste.exemplar");
            using var atividade = new Activity("pai-exemplar");
            atividade.ActivityTraceFlags = ActivityTraceFlags.Recorded;
            atividade.Start();

            contador.Add(1, new TagList
            {
                { "db.client.connection.pool.name", "senha_segredo" }
            });

            Assert.True(coletores.Reader.Collect(10_000));

            Assert.Contains("teste.exemplar", coletores.Metricas.Nomes);
            Assert.NotEmpty(coletores.Metricas.Pontos);
            Assert.NotEmpty(coletores.Metricas.PontosComExemplares);
            Assert.All(coletores.Metricas.PontosComExemplares, temExemplar => Assert.False(temExemplar));
            Assert.DoesNotContain(coletores.Metricas.Pontos, ponto =>
                ponto.ContainsKey("db.client.connection.pool.name"));
            Assert.DoesNotContain(coletores.Metricas.Pontos, ponto =>
                ponto.Keys.Any(ContemSegredo) || ponto.Values.Any(ContemSegredo));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variavel, original);
        }
    }

    [Fact]
    public void ConsoleExporter_QuandoHabilitadoEmDevelopment_DeveExportarParaConsole()
    {
        var original = Console.Out;
        var saida = new StringWriter();
        try
        {
            Console.SetOut(saida);
            var builder = CriarBuilder("Development", consoleExporterEnabled: true);
            var coletores = AdicionarColetores(builder);
            using var source = new ActivitySource("PaperFlow.Testes");
            using var provider = builder.Services.BuildServiceProvider();
            var tracerProvider = provider.GetRequiredService<TracerProvider>();

            using (source.StartActivity("exportar-trace"))
            {
            }

            Assert.True(tracerProvider.ForceFlush());
            Assert.Contains("service.name: PaperFlow", saida.ToString());
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    [Theory]
    [InlineData("Production", true)]
    [InlineData("Development", false)]
    public void ConsoleExporter_QuandoNaoHabilitadoExplicitamente_NaoDeveExportar(
        string ambiente,
        bool configurado)
    {
        var original = Console.Out;
        var saida = new StringWriter();
        try
        {
            Console.SetOut(saida);
            var builder = CriarBuilder(ambiente, configurado);
            using var provider = builder.Services.BuildServiceProvider();
            var tracerProvider = provider.GetRequiredService<TracerProvider>();

            using (tracerProvider.GetTracer("PaperFlow.Testes").StartRootSpan("nao-exportar-trace"))
            {
            }

            Assert.True(tracerProvider.ForceFlush());
            Assert.DoesNotContain("service.name: PaperFlow", saida.ToString());
        }
        finally
        {
            Console.SetOut(original);
        }
    }

    private static WebApplicationBuilder CriarBuilder(string ambiente, bool consoleExporterEnabled)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = ambiente
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [OpenTelemetryServiceCollectionExtensions.ConsoleExporterEnabledKey] =
                consoleExporterEnabled ? "true" : "false"
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        builder.Services.AddPaperFlowOpenTelemetry(builder.Configuration, builder.Environment);
        return builder;
    }

    private static Coletores AdicionarColetores(WebApplicationBuilder builder)
    {
        var spans = new SpanCaptureProcessor();
        var metricas = new MetricCaptureExporter();
        var reader = new BaseExportingMetricReader(metricas);

        builder.Services.AddOpenTelemetry()
            .WithTracing(tracing => tracing
                .AddSource("PaperFlow.Testes")
                .AddProcessor(spans))
            .WithMetrics(metrics => metrics.AddReader(reader));

        return new Coletores(spans, metricas, reader);
    }

    private static async Task<WebApplication> IniciarAppAsync(WebApplicationBuilder builder)
    {
        var app = builder.Build();
        app.MapGet("/teste/{id}", (HttpContext context, string id) => Results.Json(new
        {
            traceId = Activity.Current?.TraceId.ToString(),
            spanId = Activity.Current?.SpanId.ToString()
        }));
        await app.StartAsync();
        return app;
    }

    private static Uri ObterBaseAddress(WebApplication app)
    {
        var server = app.Services.GetRequiredService<IServer>();
        var endereco = server.Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new Uri(endereco);
    }

    private static string DescreverSpans(IEnumerable<Activity> spans) => string.Join(
        "\n---\n",
        spans.Select(span => $"{span.OperationName} trace={span.TraceId} span={span.SpanId} parent={span.ParentSpanId} flags={span.ActivityTraceFlags}: {string.Join(", ", span.TagObjects.Select(tag => $"{tag.Key}={tag.Value}"))}"));

    private static async Task<Activity> EsperarSpanAsync(
        SpanCaptureProcessor processador,
        Func<Activity, bool> predicado)
    {
        var limite = DateTime.UtcNow.AddSeconds(1);
        while (DateTime.UtcNow < limite)
        {
            var span = processador.Spans.FirstOrDefault(predicado);
            if (span is not null)
            {
                return span;
            }

            await Task.Delay(20);
        }

        return processador.Spans.FirstOrDefault(predicado)
            ?? throw new InvalidOperationException(DescreverSpans(processador.Spans));
    }

    private static object? ObterTag(Activity activity, string nome) => activity.GetTagItem(nome);

    private static bool TemTag(Activity activity, string nome) =>
        activity.TagObjects.Any(tag => tag.Key == nome);

    private static bool ContemSegredo(object? valor) =>
        valor?.ToString() is { } texto
        && (texto.Contains("senha_segredo", StringComparison.OrdinalIgnoreCase)
            || texto.Contains("usuario_segredo", StringComparison.OrdinalIgnoreCase)
            || texto.Contains("db_segredo", StringComparison.OrdinalIgnoreCase)
            || texto.Contains("victim@example.com", StringComparison.OrdinalIgnoreCase)
            || texto.Contains("clientes_segredo", StringComparison.OrdinalIgnoreCase)
            || texto.Contains("sp_segredo", StringComparison.OrdinalIgnoreCase));

    private sealed record TraceInfoResposta(string? TraceId, string? SpanId);

    private sealed record Coletores(
        SpanCaptureProcessor Spans,
        MetricCaptureExporter Metricas,
        BaseExportingMetricReader Reader);

    private sealed class SpanCaptureProcessor : BaseProcessor<Activity>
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

    private sealed class MetricCaptureExporter : BaseExporter<Metric>
    {
        public List<string> Nomes { get; } = new();

        public List<Dictionary<string, object?>> Pontos { get; } = new();

        public List<bool> PontosComExemplares { get; } = new();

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
                    PontosComExemplares.Add(ponto.TryGetExemplars(out _));
                }
            }

            return ExportResult.Success;
        }
    }
}

[CollectionDefinition("OpenTelemetry", DisableParallelization = true)]
public sealed class OpenTelemetryCollectionDefinition;
