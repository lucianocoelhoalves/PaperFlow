
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting.WindowsServices;
using PaperFlow.Components;
using PaperFlow.Exceptions;
using PaperFlow.HealthChecks;
using PaperFlow.Models;
using PaperFlow.Observability;
using PaperFlow.Services;
using PaperFlow.Validators;
using Quartz;
using Radzen;
using Scalar.AspNetCore;

var isWindowsService = WindowsServiceHelpers.IsWindowsService();

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = isWindowsService ? AppContext.BaseDirectory : default
});

builder.Logging.Configure(options =>
{
    options.ActivityTrackingOptions =
        ActivityTrackingOptions.SpanId |
        ActivityTrackingOptions.TraceId |
        ActivityTrackingOptions.ParentId;
});

if (isWindowsService)
{
    builder.Host.UseWindowsService();
}

var connectionString = builder.Configuration.GetConnectionString("PaperFlowContext");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("ConnectionStrings:PaperFlowContext não configurada. Defina a variável de ambiente ConnectionStrings__PaperFlowContext ou a user secret em Development.");
}

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddRadzenComponents();
builder.Services.AddHttpClient();
builder.Services.AddPaperFlowOpenTelemetry(builder.Configuration, builder.Environment);
builder.Services.AddControllers().AddJsonOptions(options =>
{
    options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
    options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.Configure<ApiBehaviorOptions>(options => options.SuppressModelStateInvalidFilter = true);

builder.Services.AddDbContextFactory<PaperFlowContext>(options =>
    options.UseNpgsql(connectionString, postgres => postgres.MigrationsAssembly(typeof(PaperFlowContext).Assembly.FullName)));

builder.Services.AddScoped<ICategoriaService, CategoriaService>();
builder.Services.AddScoped<IProdutoService, ProdutoService>();
builder.Services.AddScoped<IClienteService, ClienteService>();
builder.Services.AddScoped<IEnderecoService, EnderecoService>();
builder.Services.AddScoped<IPedidoService, PedidoService>();
builder.Services.AddScoped<IItemPedidoService, ItemPedidoService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<IAppNotificationService, AppNotificationService>();
builder.Services.AddScoped<IConfirmService, ConfirmService>();
builder.Services.AddScoped<IApiClient, ApiClient>();
builder.Services.AddScoped<IViaCepService, ViaCepService>();
builder.Services.AddSingleton<IAppClock, AppClock>();

builder.Services.AddSingleton<JobSchedulerSerialization>();
builder.Services.AddScoped<JobAgendadoService>();
builder.Services.AddScoped<IJobAgendadoService>(provider => provider.GetRequiredService<JobAgendadoService>());
builder.Services.AddScoped<IJobAgendadoConsulta>(provider => provider.GetRequiredService<JobAgendadoService>());
builder.Services.AddScoped<JobExecucaoService>();
builder.Services.AddScoped<IJobExecucaoService>(provider => provider.GetRequiredService<JobExecucaoService>());
builder.Services.AddScoped<IJobExecucaoConsulta>(provider => provider.GetRequiredService<JobExecucaoService>());
builder.Services.AddScoped<IJobExecucaoRecuperacao>(provider => provider.GetRequiredService<JobExecucaoService>());
builder.Services.AddScoped<IRelatorioMovimentoService, RelatorioMovimentoService>();
builder.Services.AddScoped<IRelatorioMovimentoHtmlRenderer, RelatorioMovimentoHtmlRenderer>();
builder.Services.AddScoped<IEmailService, SmtpEmailService>();
builder.Services.AddScoped<MovimentoPedidosWorkflowService>();
builder.Services.AddScoped<IMovimentoPedidosWorkflowService>(provider => provider.GetRequiredService<MovimentoPedidosWorkflowService>());
builder.Services.AddSingleton<QuartzJobSchedulerService>();
builder.Services.AddSingleton<IJobSchedulerService>(provider => provider.GetRequiredService<QuartzJobSchedulerService>());
builder.Services.AddSingleton<IJobSchedulerOperacoesInternas>(provider => provider.GetRequiredService<QuartzJobSchedulerService>());
builder.Services.AddSingleton<IJobSchedulerConsulta>(provider => provider.GetRequiredService<QuartzJobSchedulerService>());
builder.Services.AddSingleton<IJobSchedulerDispatch>(provider => provider.GetRequiredService<QuartzJobSchedulerService>());
builder.Services.AddSingleton<IJobSchedulerManutencao>(provider => provider.GetRequiredService<QuartzJobSchedulerService>());
builder.Services.Configure<EmailOptions>(builder.Configuration.GetSection(EmailOptions.SectionName));

builder.Services.AddQuartz(quartz =>
{
    quartz.AddJobType<MovimentoPedidosJob>();
    quartz.UsePersistentStore(store =>
    {
        store.UsePostgres(connectionString);
        store.ProvisionSchema();
    });
});
builder.Services.AddQuartzHostedService(options => options.WaitForJobsToComplete = true);
builder.Services.AddHostedService<JobAgendadoStartupHostedService>();

builder.Services.AddScoped<CategoriaValidator>();
builder.Services.AddScoped<ProdutoValidator>();
builder.Services.AddScoped<ClienteValidator>();
builder.Services.AddScoped<EnderecoValidator>();
builder.Services.AddScoped<PedidoValidator>();
builder.Services.AddScoped<ItemPedidoValidator>();
builder.Services.AddScoped<JobAgendadoValidator>();
builder.Services.AddScoped<DashboardPeriodoValidator>();

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>(
        "database",
        failureStatus: HealthStatus.Unhealthy,
        tags: new[] { "ready" },
        timeout: TimeSpan.FromSeconds(5));

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
    app.MapOpenApi();
    app.MapScalarApiReference();
}
else
{
    app.UseExceptionHandler();
    app.UseHsts();
}

app.UseStaticFiles();
app.UseAntiforgery();

var healthStatusCodes = new Dictionary<HealthStatus, int>
{
    [HealthStatus.Healthy] = StatusCodes.Status200OK,
    [HealthStatus.Degraded] = StatusCodes.Status503ServiceUnavailable,
    [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable
};

app.MapHealthChecks("/health", new HealthCheckOptions
{
    Predicate = _ => false,
    ResponseWriter = WriteHealthResponse,
    ResultStatusCodes = healthStatusCodes
});

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResponseWriter = WriteHealthResponse,
    ResultStatusCodes = healthStatusCodes
});

app.MapControllers();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();

static async Task WriteHealthResponse(HttpContext context, HealthReport report)
{
    context.Response.ContentType = "application/json; charset=utf-8";

    var status = report.Status == HealthStatus.Healthy ? "Healthy" : "Unhealthy";

    await context.Response.WriteAsJsonAsync(new { status });
}
