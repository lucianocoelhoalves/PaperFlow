using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using PaperFlow.Observability;
using PaperFlow.Services;

namespace PaperFlow.Tests;

[Collection("OpenTelemetry")]
public class SmtpOpenTelemetryTests
{
    private const string Segredo = "segredo-smtp-123";

    [Fact]
    public async Task Smtp_EnvioBemSucedido_DeveGerarSpanFilhoEMetricasSemDadosSensiveis()
    {
        await using var servidor = new ServidorSmtpLocal();
        var builder = CriarBuilder();
        var coletores = AdicionarColetores(builder);
        using var provider = builder.Services.BuildServiceProvider();
        var tracerProvider = provider.GetRequiredService<TracerProvider>();
        _ = provider.GetRequiredService<MeterProvider>();
        var servico = CriarServico(servidor.Porta);

        using var pai = new Activity("pai-smtp")
            .SetIdFormat(ActivityIdFormat.W3C)
            .SetParentId(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded)
            .Start();
        var envio = await servico.EnviarAsync(
            $"destinatario-{Segredo}@exemplo.local",
            $"assunto-{Segredo}",
            $"<p>corpo-{Segredo}</p>");

        Assert.True(envio.Success, envio.Message);
        Assert.Contains(servidor.Comandos, comando => comando.StartsWith("MAIL FROM", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(servidor.Comandos, comando => comando.StartsWith("RCPT TO", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(servidor.Comandos, comando => comando.StartsWith("DATA", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(servidor.Comandos, comando => comando.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase));

        Assert.True(tracerProvider.ForceFlush());
        Assert.True(coletores.Reader.Collect(10_000));

        var span = Assert.Single(coletores.Spans.Spans, item =>
            item.Source.Name == SmtpInstrumentation.ActivitySourceName
            && item.OperationName == SmtpInstrumentation.OperationName);

        Assert.Equal(pai.TraceId, span.TraceId);
        Assert.Equal(pai.SpanId, span.ParentSpanId);
        Assert.Equal(SmtpInstrumentation.SendOperation, ObterTag(span, SmtpInstrumentation.OperationTagName)?.ToString());
        Assert.Equal(SmtpInstrumentation.ResultSuccess, ObterTag(span, SmtpInstrumentation.ResultTagName)?.ToString());
        Assert.Empty(span.Events);
        Assert.Equal(string.Empty, span.StatusDescription ?? string.Empty);
        AssertTecnicasSeguras(span.TagObjects);

        Assert.Single(
            coletores.Metricas.Nomes,
            nome => nome == SmtpInstrumentation.AttemptsInstrumentName);
        Assert.Single(
            coletores.Metricas.Nomes,
            nome => nome == SmtpInstrumentation.DurationInstrumentName);

        var tentativa = Assert.Single(
            coletores.Metricas.Pontos,
            ponto => ponto.Nome == SmtpInstrumentation.AttemptsInstrumentName
                && Tag(ponto, SmtpInstrumentation.ResultTagName) == SmtpInstrumentation.ResultSuccess);
        Assert.Equal(SmtpInstrumentation.SendOperation, Tag(tentativa, SmtpInstrumentation.OperationTagName));
        AssertTecnicasSeguras(tentativa);
        Assert.Single(coletores.Metricas.Contadores, contador => contador.Valor >= 1);

        var duracao = Assert.Single(
            coletores.Metricas.Pontos,
            ponto => ponto.Nome == SmtpInstrumentation.DurationInstrumentName
                && Tag(ponto, SmtpInstrumentation.ResultTagName) == SmtpInstrumentation.ResultSuccess);
        AssertTecnicasSeguras(duracao);
        var historico = Assert.Single(coletores.Metricas.Historicos);
        Assert.True(historico.Contagem >= 1);
    }

    [Fact]
    public async Task Smtp_AutenticacaoConfigurada_DeveExercitarAuthESanitizarCredenciais()
    {
        await using var servidor = new ServidorSmtpLocal();
        var builder = CriarBuilder();
        var coletores = AdicionarColetores(builder);
        using var provider = builder.Services.BuildServiceProvider();
        var tracerProvider = provider.GetRequiredService<TracerProvider>();
        _ = provider.GetRequiredService<MeterProvider>();
        var servico = CriarServico(servidor.Porta, $"usuario-{Segredo}", $"senha-{Segredo}");

        var envio = await servico.EnviarAsync(
            "destinatario@exemplo.local",
            "assunto",
            "<p>corpo</p>");

        Assert.True(envio.Success, envio.Message);
        Assert.Contains(servidor.Comandos, comando => comando.StartsWith("AUTH", StringComparison.OrdinalIgnoreCase));

        Assert.True(tracerProvider.ForceFlush());
        Assert.True(coletores.Reader.Collect(10_000));

        var span = Assert.Single(coletores.Spans.Spans, item =>
            item.Source.Name == SmtpInstrumentation.ActivitySourceName);
        Assert.Equal(SmtpInstrumentation.ResultSuccess, ObterTag(span, SmtpInstrumentation.ResultTagName)?.ToString());
        AssertTecnicasSeguras(span.TagObjects);
        AssertTecnicasSeguras(span.Events.SelectMany(@event => @event.Tags));
        Assert.All(
            coletores.Metricas.Pontos.Where(ponto =>
                ponto.Nome == SmtpInstrumentation.AttemptsInstrumentName
                || ponto.Nome == SmtpInstrumentation.DurationInstrumentName),
            AssertTecnicasSeguras);
    }

    [Fact]
    public async Task Smtp_FalhaComRespostaSensivel_NaoDeveExporMensagemNaTelemetria()
    {
        await using var servidor = new ServidorSmtpLocal(comando =>
            comando.StartsWith("RCPT TO", StringComparison.OrdinalIgnoreCase)
                ? $"550 {Segredo}"
                : "250 OK");
        var builder = CriarBuilder();
        var coletores = AdicionarColetores(builder);
        using var provider = builder.Services.BuildServiceProvider();
        var tracerProvider = provider.GetRequiredService<TracerProvider>();
        _ = provider.GetRequiredService<MeterProvider>();
        var servico = CriarServico(servidor.Porta);

        var envio = await servico.EnviarAsync(
            "destinatario@exemplo.local",
            "assunto",
            "<p>corpo</p>");

        Assert.False(envio.Success);
        Assert.Contains(Segredo, envio.Message);

        Assert.True(tracerProvider.ForceFlush());
        Assert.True(coletores.Reader.Collect(10_000));

        var span = Assert.Single(coletores.Spans.Spans, item =>
            item.Source.Name == SmtpInstrumentation.ActivitySourceName);
        Assert.Equal(SmtpInstrumentation.ResultFailure, ObterTag(span, SmtpInstrumentation.ResultTagName)?.ToString());
        Assert.False(string.IsNullOrWhiteSpace(ObterTag(span, SmtpInstrumentation.ErrorTypeTagName)?.ToString()));
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Equal(string.Empty, span.StatusDescription ?? string.Empty);
        Assert.Empty(span.Events);
        AssertTecnicasSeguras(span.TagObjects);

        var ponto = Assert.Single(
            coletores.Metricas.Pontos,
            item => item.Nome == SmtpInstrumentation.AttemptsInstrumentName
                && Tag(item, SmtpInstrumentation.ResultTagName) == SmtpInstrumentation.ResultFailure);
        Assert.False(string.IsNullOrWhiteSpace(Tag(ponto, SmtpInstrumentation.ErrorTypeTagName)));
        AssertTecnicasSeguras(ponto);
        Assert.All(
            coletores.Metricas.Pontos.Where(ponto =>
                ponto.Nome == SmtpInstrumentation.AttemptsInstrumentName
                || ponto.Nome == SmtpInstrumentation.DurationInstrumentName),
            AssertTecnicasSeguras);
        Assert.DoesNotContain(
            coletores.Metricas.Pontos.Where(ponto =>
                ponto.Nome == SmtpInstrumentation.AttemptsInstrumentName
                || ponto.Nome == SmtpInstrumentation.DurationInstrumentName),
            item => item.Tags.Values.Any(ContemSegredo));
    }

    [Fact]
    public async Task Smtp_FalhasDeValidacao_NaoDevemCriarSpanNemDuracao()
    {
        var builder = CriarBuilder();
        var coletores = AdicionarColetores(builder);
        using var provider = builder.Services.BuildServiceProvider();
        var tracerProvider = provider.GetRequiredService<TracerProvider>();
        _ = provider.GetRequiredService<MeterProvider>();

        var semConfiguracao = new SmtpEmailService(Options.Create(new EmailOptions
        {
            Host = string.Empty,
            Remetente = "remetente@exemplo.local"
        }));
        var semDestinatario = CriarServico(25);

        Assert.False((await semConfiguracao.EnviarAsync("destinatario@exemplo.local", "assunto", "<p>corpo</p>")).Success);
        Assert.False((await semDestinatario.EnviarAsync(string.Empty, "assunto", "<p>corpo</p>")).Success);

        Assert.True(tracerProvider.ForceFlush());
        Assert.True(coletores.Reader.Collect(10_000));

        Assert.DoesNotContain(
            coletores.Spans.Spans,
            span => span.Source.Name == SmtpInstrumentation.ActivitySourceName);
        Assert.DoesNotContain(
            coletores.Metricas.Nomes,
            nome => nome == SmtpInstrumentation.DurationInstrumentName);
        Assert.Contains(
            coletores.Metricas.Pontos,
            ponto => ponto.Nome == SmtpInstrumentation.AttemptsInstrumentName
                && Tag(ponto, SmtpInstrumentation.ResultTagName) == SmtpInstrumentation.ResultInvalidConfiguration);
        Assert.Contains(
            coletores.Metricas.Pontos,
            ponto => ponto.Nome == SmtpInstrumentation.AttemptsInstrumentName
                && Tag(ponto, SmtpInstrumentation.ResultTagName) == SmtpInstrumentation.ResultInvalidRecipient);
    }

    [Fact]
    public void Smtp_ProcessorDeveRemoverTagsDesconhecidasEStatusSensivel()
    {
        var builder = CriarBuilder();
        var coletores = AdicionarColetores(builder);
        using var provider = builder.Services.BuildServiceProvider();
        var tracerProvider = provider.GetRequiredService<TracerProvider>();
        using var source = new ActivitySource(SmtpInstrumentation.ActivitySourceName);

        using (var atividade = source.StartActivity("PaperFlow.Smtp.Send", ActivityKind.Client))
        {
            Assert.NotNull(atividade);
            atividade.SetTag(SmtpInstrumentation.OperationTagName, SmtpInstrumentation.SendOperation);
            atividade.SetTag("smtp.host", "smtp.exemplo.local");
            atividade.SetTag("email.destinatario", $"destinatario-{Segredo}@exemplo.local");
            atividade.SetTag("email.assunto", $"assunto-{Segredo}");
            atividade.SetStatus(ActivityStatusCode.Error, $"erro-{Segredo}");
        }

        Assert.True(tracerProvider.ForceFlush());

        var span = Assert.Single(coletores.Spans.Spans, item =>
            item.Source.Name == SmtpInstrumentation.ActivitySourceName);
        Assert.Equal(string.Empty, span.StatusDescription ?? string.Empty);
        AssertTecnicasSeguras(span.TagObjects);
        Assert.DoesNotContain(span.TagObjects, tag => tag.Key is "smtp.host" or "email.destinatario" or "email.assunto");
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
        var spans = new SmtpSpanCaptureProcessor();
        var metricas = new SmtpMetricCaptureExporter();
        var reader = new BaseExportingMetricReader(metricas);

        builder.Services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddProcessor(spans))
            .WithMetrics(metrics => metrics.AddReader(reader));

        return new Coletores(spans, metricas, reader);
    }

    private static SmtpEmailService CriarServico(
        int porta,
        string usuario = "",
        string senha = "") =>
        new(Options.Create(new EmailOptions
        {
            Host = "127.0.0.1",
            Port = porta,
            UseSsl = false,
            UseStartTls = false,
            Usuario = usuario,
            Senha = senha,
            Remetente = "remetente@exemplo.local",
            NomeRemetente = "PaperFlow",
            TimeoutSegundos = 5
        }));

    private static object? ObterTag(Activity activity, string nome) => activity.GetTagItem(nome);

    private static string? Tag(PontoCapturado ponto, string nome) =>
        ponto.Tags.TryGetValue(nome, out var valor) ? valor?.ToString() : null;

    private static bool ContemSegredo(object? valor) =>
        valor?.ToString() is { } texto && texto.Contains(Segredo, StringComparison.OrdinalIgnoreCase);

    private static void AssertTecnicasSeguras(IEnumerable<KeyValuePair<string, object?>> tags)
    {
        var itens = tags.ToArray();
        Assert.All(itens, item => Assert.Contains(item.Key, SmtpInstrumentation.AllowedTagKeys));
        Assert.DoesNotContain(itens, item => ContemSegredo(item.Key) || ContemSegredo(item.Value));
    }

    private static void AssertTecnicasSeguras(PontoCapturado ponto) =>
        AssertTecnicasSeguras(ponto.Tags);

    private sealed record PontoCapturado(string Nome, Dictionary<string, object?> Tags);

    private sealed record Coletores(
        SmtpSpanCaptureProcessor Spans,
        SmtpMetricCaptureExporter Metricas,
        BaseExportingMetricReader Reader);

    private sealed class SmtpSpanCaptureProcessor : BaseProcessor<Activity>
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

    private sealed class SmtpMetricCaptureExporter : BaseExporter<Metric>
    {
        public List<string> Nomes { get; } = new();

        public List<PontoCapturado> Pontos { get; } = new();

        public List<(string Nome, long Valor)> Contadores { get; } = new();

        public List<(string Nome, long Contagem, double Soma)> Historicos { get; } = new();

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

                    Pontos.Add(new PontoCapturado(metric.Name, tags));

                    if (metric.Name == SmtpInstrumentation.AttemptsInstrumentName)
                    {
                        Contadores.Add((metric.Name, ponto.GetSumLong()));
                    }
                    else if (metric.Name == SmtpInstrumentation.DurationInstrumentName)
                    {
                        Historicos.Add((metric.Name, ponto.GetHistogramCount(), ponto.GetHistogramSum()));
                    }
                }
            }

            return ExportResult.Success;
        }
    }

    private sealed class ServidorSmtpLocal : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _cancelamento = new();
        private readonly ConcurrentQueue<string> _comandos = new();
        private readonly Task _loop;

        public ServidorSmtpLocal(Func<string, string>? responder = null)
        {
            Responder = responder;
            _listener.Start();
            Porta = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _loop = LoopAsync();
        }

        public int Porta { get; }

        public Func<string, string>? Responder { get; }

        public IReadOnlyList<string> Comandos => _comandos.ToArray();

        public async ValueTask DisposeAsync()
        {
            await _cancelamento.CancelAsync();
            _listener.Stop();

            try
            {
                await _loop;
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }

            _cancelamento.Dispose();
        }

        private async Task LoopAsync()
        {
            try
            {
                while (!_cancelamento.IsCancellationRequested)
                {
                    using var cliente = await _listener.AcceptTcpClientAsync(_cancelamento.Token);
                    await AtenderAsync(cliente);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private async Task AtenderAsync(TcpClient cliente)
        {
            using (cliente)
            {
                using var stream = cliente.GetStream();
                using var leitor = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
                using var escritor = new StreamWriter(stream, new UTF8Encoding(false), 1024, leaveOpen: true)
                {
                    AutoFlush = true,
                    NewLine = "\r\n"
                };

                await EscreverAsync(escritor, "220 localhost SMTP local");

                var modoDados = false;
                var aguardandoUsuario = false;
                var aguardandoSenha = false;

                while (await leitor.ReadLineAsync() is { } linha)
                {
                    _comandos.Enqueue(linha);

                    if (modoDados)
                    {
                        if (linha == ".")
                        {
                            modoDados = false;
                            await EscreverAsync(escritor, Responder?.Invoke("DATA") ?? "250 OK");
                        }

                        continue;
                    }

                    if (aguardandoUsuario)
                    {
                        aguardandoUsuario = false;
                        aguardandoSenha = true;
                        await EscreverAsync(escritor, "334 UGFzc3dvcmQ6");
                        continue;
                    }

                    if (aguardandoSenha)
                    {
                        aguardandoSenha = false;
                        await EscreverAsync(escritor, "235 2.7.0 Authentication successful");
                        continue;
                    }

                    if (linha.StartsWith("EHLO", StringComparison.OrdinalIgnoreCase)
                        || linha.StartsWith("HELO", StringComparison.OrdinalIgnoreCase))
                    {
                        await EscreverAsync(escritor, "250-localhost");
                        await EscreverAsync(escritor, "250-AUTH PLAIN LOGIN");
                        await EscreverAsync(escritor, "250 SIZE 10000000");
                    }
                    else if (linha.StartsWith("AUTH PLAIN", StringComparison.OrdinalIgnoreCase))
                    {
                        await EscreverAsync(escritor, "235 2.7.0 Authentication successful");
                    }
                    else if (linha.StartsWith("AUTH LOGIN", StringComparison.OrdinalIgnoreCase))
                    {
                        aguardandoUsuario = true;
                        await EscreverAsync(escritor, "334 VXNlcm5hbWU6");
                    }
                    else if (linha.StartsWith("MAIL FROM", StringComparison.OrdinalIgnoreCase))
                    {
                        await EscreverAsync(escritor, Responder?.Invoke(linha) ?? "250 OK");
                    }
                    else if (linha.StartsWith("RCPT TO", StringComparison.OrdinalIgnoreCase))
                    {
                        await EscreverAsync(escritor, Responder?.Invoke(linha) ?? "250 OK");
                    }
                    else if (linha.StartsWith("DATA", StringComparison.OrdinalIgnoreCase))
                    {
                        modoDados = true;
                        await EscreverAsync(escritor, "354 End data with <CR><LF>.<CR><LF>");
                    }
                    else if (linha.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase))
                    {
                        await EscreverAsync(escritor, "221 Bye");
                        break;
                    }
                    else
                    {
                        await EscreverAsync(escritor, "250 OK");
                    }
                }
            }
        }

        private static Task EscreverAsync(StreamWriter escritor, string linha) =>
            escritor.WriteLineAsync(linha);
    }
}
