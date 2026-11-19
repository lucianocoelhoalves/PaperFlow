
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PaperFlow.Components;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Validators;
using Radzen;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("PaperFlowContext");
if (string.IsNullOrWhiteSpace(connectionString))
{
    builder.Configuration.AddUserSecrets<Program>();
    connectionString = builder.Configuration.GetConnectionString("PaperFlowContext");
}

if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("ConnectionStrings:PaperFlowContext não configurada. Defina a user secret ou a variável de ambiente ConnectionStrings__PaperFlowContext.");
}

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddRadzenComponents();
builder.Services.AddHttpClient();
builder.Services.AddControllers().AddJsonOptions(options =>
{
    options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
    options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});
builder.Services.AddOpenApi();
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

builder.Services.AddScoped<CategoriaValidator>();
builder.Services.AddScoped<ProdutoValidator>();
builder.Services.AddScoped<ClienteValidator>();
builder.Services.AddScoped<EnderecoValidator>();
builder.Services.AddScoped<PedidoValidator>();
builder.Services.AddScoped<ItemPedidoValidator>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStaticFiles();
app.UseAntiforgery();

app.MapControllers();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();
