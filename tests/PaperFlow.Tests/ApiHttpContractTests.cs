using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PaperFlow.Controllers.Api;
using PaperFlow.Exceptions;
using PaperFlow.Models;
using PaperFlow.Services;
using PaperFlow.Services.Enums;
using PaperFlow.Validators;

namespace PaperFlow.Tests;

public class ApiHttpContractTests
{
    [Fact]
    public async Task ListarCategorias_DeveRetornar200ComJsonCamelCase()
    {
        await using var servidor = await ApiTestServer.CriarAsync();
        using var cliente = servidor.CriarCliente();

        var resposta = await cliente.GetAsync("/api/categorias");

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal("application/json", resposta.Content.Headers.ContentType?.MediaType);
        using var documento = JsonDocument.Parse(await resposta.Content.ReadAsStringAsync());
        var categoria = Assert.Single(documento.RootElement.EnumerateArray());
        Assert.Equal(3, categoria.GetProperty("idCategoria").GetInt32());
        Assert.Equal("Bebidas", categoria.GetProperty("nome").GetString());
        Assert.False(categoria.TryGetProperty("produtos", out _));
    }

    [Fact]
    public async Task ObterCategoria_Inexistente_DeveRetornar404()
    {
        await using var servidor = await ApiTestServer.CriarAsync();
        servidor.Categorias.Categoria = null;
        using var cliente = servidor.CriarCliente();

        var resposta = await cliente.GetAsync("/api/categorias/99");

        Assert.Equal(HttpStatusCode.NotFound, resposta.StatusCode);
    }

    [Fact]
    public async Task ObterCategoria_ComIdNaoInteiro_DeveRetornar404PelaConstraintDaRota()
    {
        await using var servidor = await ApiTestServer.CriarAsync();
        using var cliente = servidor.CriarCliente();

        var resposta = await cliente.GetAsync("/api/categorias/nope");

        Assert.Equal(HttpStatusCode.NotFound, resposta.StatusCode);
    }

    [Fact]
    public async Task AlterarCategoria_DeveAssinarIdDaRotaNoCorpoEManterEnvelopeDeSucesso()
    {
        await using var servidor = await ApiTestServer.CriarAsync();
        using var cliente = servidor.CriarCliente();

        var resposta = await cliente.PutAsJsonAsync(
            "/api/categorias/9",
            new { idCategoria = 1, nome = "Congelados" });

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal(9, servidor.Categorias.UltimoSalvo!.IdCategoria);
        Assert.Equal("Congelados", servidor.Categorias.UltimoSalvo.Nome);
        using var documento = JsonDocument.Parse(await resposta.Content.ReadAsStringAsync());
        Assert.True(documento.RootElement.GetProperty("success").GetBoolean());
        Assert.False(documento.RootElement.TryGetProperty("message", out _));
    }

    [Fact]
    public async Task ExcluirCategoria_ComFalhaDoServico_DeveManter200ComApiResultDeFalha()
    {
        await using var servidor = await ApiTestServer.CriarAsync();
        servidor.Categorias.ExcluirResultado = ServiceResult.Fail("Categoria com produtos vinculados.");
        using var cliente = servidor.CriarCliente();

        var resposta = await cliente.DeleteAsync("/api/categorias/4");

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal(4, servidor.Categorias.UltimoIdExcluido);
        using var documento = JsonDocument.Parse(await resposta.Content.ReadAsStringAsync());
        Assert.False(documento.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("Categoria com produtos vinculados.", documento.RootElement.GetProperty("message").GetString());
    }

    [Theory]
    [InlineData("POST", "/api/jobsagendados")]
    [InlineData("PUT", "/api/jobsagendados/9")]
    [InlineData("POST", "/api/jobsagendados/9/alternar")]
    public async Task JobsComBodyNulo_DeveRetornar200ComApiResultDeFalha(string metodo, string caminho)
    {
        await using var servidor = await ApiTestServer.CriarAsync();
        using var cliente = servidor.CriarCliente();
        using var requisicao = new HttpRequestMessage(new HttpMethod(metodo), caminho)
        {
            Content = new StringContent("null", Encoding.UTF8, "application/json")
        };

        using var resposta = await cliente.SendAsync(requisicao);
        var corpo = await resposta.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal("application/json", resposta.Content.Headers.ContentType?.MediaType);
        using var documento = JsonDocument.Parse(corpo);
        Assert.False(documento.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("Requisição inválida.", documento.RootElement.GetProperty("message").GetString());
        Assert.Empty(documento.RootElement.GetProperty("errors").EnumerateObject());
        Assert.DoesNotContain("NullReferenceException", corpo);
        Assert.Equal(0, servidor.Jobs.SalvarChamadas);
        Assert.Null(servidor.Jobs.UltimoIdAlternado);
    }

    [Theory]
    [InlineData("POST", "/api/categorias")]
    [InlineData("PUT", "/api/categorias/9")]
    [InlineData("POST", "/api/produtos")]
    [InlineData("PUT", "/api/produtos/9")]
    [InlineData("POST", "/api/clientes")]
    [InlineData("PUT", "/api/clientes/9")]
    [InlineData("POST", "/api/enderecos/cliente/7")]
    public async Task CadastrosComBodyNulo_DeveRetornar200ComApiResultDeFalha(string metodo, string caminho)
    {
        await using var servidor = await ApiTestServer.CriarAsync();
        using var cliente = servidor.CriarCliente();
        using var requisicao = new HttpRequestMessage(new HttpMethod(metodo), caminho)
        {
            Content = new StringContent("null", Encoding.UTF8, "application/json")
        };

        using var resposta = await cliente.SendAsync(requisicao);
        var corpo = await resposta.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal("application/json", resposta.Content.Headers.ContentType?.MediaType);
        using var documento = JsonDocument.Parse(corpo);
        Assert.False(documento.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("Requisição inválida.", documento.RootElement.GetProperty("message").GetString());
        Assert.Empty(documento.RootElement.GetProperty("errors").EnumerateObject());
        Assert.DoesNotContain("NullReferenceException", corpo);
        Assert.Null(servidor.Categorias.UltimoSalvo);
        Assert.Null(servidor.Produtos.UltimoSalvo);
        Assert.Null(servidor.Clientes.UltimoSalvo);
        Assert.Null(servidor.Enderecos.UltimoSalvo);
    }

    [Fact]
    public async Task AlterarCliente_DeveAssinarIdDaRotaEInformarInclusaoFalsa()
    {
        await using var servidor = await ApiTestServer.CriarAsync();
        using var cliente = servidor.CriarCliente();

        var resposta = await cliente.PutAsJsonAsync(
            "/api/clientes/9",
            new
            {
                nome = "Ana",
                email = "ana@example.com",
                cpf = "12345678901",
                dataNascimento = "1990-01-01T00:00:00"
            });

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal(9, servidor.Clientes.UltimoSalvo!.IdUsuario);
        Assert.False(servidor.Clientes.UltimaInclusao);
    }

    [Fact]
    public async Task CriarPedido_DeveFazerBindDoCorpoJsonEChamarServicoComValoresRecebidos()
    {
        await using var servidor = await ApiTestServer.CriarAsync();
        using var cliente = servidor.CriarCliente();

        var resposta = await cliente.PostAsJsonAsync(
            "/api/pedidos",
            new
            {
                clienteId = 7,
                dataPrevisaoEntrega = "2026-12-10T00:00:00",
                itens = new[] { new { idProduto = 3, quantidade = 2, valorUnitario = 12.5 } }
            });

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal(7, servidor.Pedidos.ClienteId);
        Assert.Equal(new DateTime(2026, 12, 10), servidor.Pedidos.Previsao);
        var item = Assert.Single(servidor.Pedidos.Itens!);
        Assert.Equal(3, item.IdProduto);
        Assert.Equal(2, item.Quantidade);
        Assert.Equal(12.5, item.ValorUnitario);

        using var documento = JsonDocument.Parse(await resposta.Content.ReadAsStringAsync());
        Assert.True(documento.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal(7, documento.RootElement.GetProperty("value").GetProperty("idPedido").GetInt32());
    }

    [Fact]
    public async Task Dashboard_ComPeriodoInvalido_DeveRetornar400ComMensagemSemConsultarServico()
    {
        await using var servidor = await ApiTestServer.CriarAsync();
        using var cliente = servidor.CriarCliente();

        var resposta = await cliente.GetAsync("/api/dashboard?periodo=Personalizado");
        var corpo = await resposta.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        Assert.Contains("Informe a data inicial e a data final do período personalizado.", corpo);
        Assert.Equal(0, servidor.Dashboard.ChamadasObterAsync);
    }

    [Fact]
    public async Task Dashboard_ComPeriodoPersonalizadoValido_DeveFazerBindDosParametrosDeQuery()
    {
        await using var servidor = await ApiTestServer.CriarAsync();
        using var cliente = servidor.CriarCliente();

        var resposta = await cliente.GetAsync(
            "/api/dashboard?periodo=Personalizado&dataInicial=2026-11-01&dataFinal=2026-11-19");

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal(DashboardPeriodo.Personalizado, servidor.Dashboard.UltimoPeriodo);
        Assert.Equal(new DateTime(2026, 11, 1), servidor.Dashboard.UltimaInicial);
        Assert.Equal(new DateTime(2026, 11, 19), servidor.Dashboard.UltimaFinal);
    }

    [Fact]
    public async Task AlternarJob_DeveFazerBindDaRotaEDoCorpoBooleano()
    {
        await using var servidor = await ApiTestServer.CriarAsync();
        using var cliente = servidor.CriarCliente();

        var resposta = await cliente.PostAsJsonAsync(
            "/api/jobsagendados/9/alternar",
            new { ativo = false });

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal(9, servidor.Jobs.UltimoIdAlternado);
        Assert.False(servidor.Jobs.UltimoAtivo);
        using var documento = JsonDocument.Parse(await resposta.Content.ReadAsStringAsync());
        Assert.True(documento.RootElement.GetProperty("success").GetBoolean());
    }

    [Fact]
    public async Task EndpointInexistente_DeveRetornar404()
    {
        await using var servidor = await ApiTestServer.CriarAsync();
        using var cliente = servidor.CriarCliente();

        var resposta = await cliente.GetAsync("/api/inexistente");

        Assert.Equal(HttpStatusCode.NotFound, resposta.StatusCode);
    }

    [Fact]
    public async Task EndpointQueLancaExcecao_DeveRetornar500ProblemJsonSemDetalhesDaExcecao()
    {
        await using var servidor = await ApiTestServer.CriarAsync();
        using var cliente = servidor.CriarCliente();

        var resposta = await cliente.GetAsync("/teste/erro");
        var corpo = await resposta.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, resposta.StatusCode);
        Assert.Equal("application/problem+json", resposta.Content.Headers.ContentType?.MediaType);
        using var documento = JsonDocument.Parse(corpo);
        var raiz = documento.RootElement;
        Assert.Equal(500, raiz.GetProperty("status").GetInt32());
        Assert.Equal("Erro interno do servidor", raiz.GetProperty("title").GetString());
        Assert.Equal(
            "Ocorreu um erro inesperado. Tente novamente mais tarde.",
            raiz.GetProperty("detail").GetString());
        Assert.DoesNotContain("senha-secreta", corpo);
        Assert.DoesNotContain("InvalidOperationException", corpo);
    }

    private sealed class ApiTestServer : IAsyncDisposable
    {
        private readonly WebApplication _app;

        private ApiTestServer(
            WebApplication app,
            Uri baseAddress,
            CategoriaServiceFalso categorias,
            ProdutoServiceFalso produtos,
            ClienteServiceFalso clientes,
            EnderecoServiceFalso enderecos,
            DashboardServiceFalso dashboard,
            PedidoServiceFalso pedidos,
            JobAgendadoServiceFalso jobs,
            JobExecucaoConsultaFalso execucoes,
            JobSchedulerDispatchFalso agendamentos)
        {
            _app = app;
            BaseAddress = baseAddress;
            Categorias = categorias;
            Produtos = produtos;
            Clientes = clientes;
            Enderecos = enderecos;
            Dashboard = dashboard;
            Pedidos = pedidos;
            Jobs = jobs;
            Execucoes = execucoes;
            Agendamentos = agendamentos;
        }

        public Uri BaseAddress { get; }

        public CategoriaServiceFalso Categorias { get; }

        public ProdutoServiceFalso Produtos { get; }

        public ClienteServiceFalso Clientes { get; }

        public EnderecoServiceFalso Enderecos { get; }

        public DashboardServiceFalso Dashboard { get; }

        public PedidoServiceFalso Pedidos { get; }

        public JobAgendadoServiceFalso Jobs { get; }

        public JobExecucaoConsultaFalso Execucoes { get; }

        public JobSchedulerDispatchFalso Agendamentos { get; }

        public static async Task<ApiTestServer> CriarAsync()
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Testing"
            });
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");

            var categorias = new CategoriaServiceFalso
            {
                Categoria = new CategoriaModel { IdCategoria = 3, Nome = "Bebidas" },
                Categorias = new[] { new CategoriaModel { IdCategoria = 3, Nome = "Bebidas" } }
            };
            var produtos = new ProdutoServiceFalso();
            var clientes = new ClienteServiceFalso();
            var enderecos = new EnderecoServiceFalso();
            var dashboard = new DashboardServiceFalso();
            var pedidos = new PedidoServiceFalso();
            var jobs = new JobAgendadoServiceFalso
            {
                Job = new JobAgendadoModel { IdJobAgendado = 9, Nome = "Job", Ativo = true }
            };
            var execucoes = new JobExecucaoConsultaFalso();
            var agendamentos = new JobSchedulerDispatchFalso();

            builder.Services.AddSingleton<ICategoriaService>(categorias);
            builder.Services.AddSingleton<IProdutoService>(produtos);
            builder.Services.AddSingleton<IClienteService>(clientes);
            builder.Services.AddSingleton<IEnderecoService>(enderecos);
            builder.Services.AddSingleton<IDashboardService>(dashboard);
            builder.Services.AddSingleton<DashboardPeriodoValidator>();
            builder.Services.AddSingleton<IPedidoService>(pedidos);
            builder.Services.AddSingleton<IJobAgendadoService>(jobs);
            builder.Services.AddSingleton<IJobExecucaoConsulta>(execucoes);
            builder.Services.AddSingleton<IJobSchedulerDispatch>(agendamentos);

            builder.Services.AddControllers()
                .AddApplicationPart(typeof(CategoriasController).Assembly)
                .AddJsonOptions(options =>
                {
                    options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
                    options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
                });
            builder.Services.AddProblemDetails();
            builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
            builder.Services.Configure<ApiBehaviorOptions>(
                options => options.SuppressModelStateInvalidFilter = true);

            var app = builder.Build();
            app.UseExceptionHandler();
            app.MapGet("/teste/erro", () =>
            {
                throw new InvalidOperationException("senha-secreta");
            });
            app.MapControllers();

            await app.StartAsync();
            var server = app.Services.GetRequiredService<IServer>();
            var endereco = server.Features.Get<IServerAddressesFeature>()!.Addresses.First();
            return new ApiTestServer(
                app,
                new Uri(endereco),
                categorias,
                produtos,
                clientes,
                enderecos,
                dashboard,
                pedidos,
                jobs,
                execucoes,
                agendamentos);
        }

        public HttpClient CriarCliente() => new() { BaseAddress = BaseAddress };

        public async ValueTask DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    private sealed class CategoriaServiceFalso : ICategoriaService
    {
        public CategoriaModel? Categoria { get; set; }

        public IReadOnlyList<CategoriaModel> Categorias { get; init; } = Array.Empty<CategoriaModel>();

        public ServiceResult ExcluirResultado { get; set; } = ServiceResult.Ok();

        public CategoriaModel? UltimoSalvo { get; private set; }

        public int? UltimoIdExcluido { get; private set; }

        public Task<IReadOnlyList<CategoriaModel>> ListarAsync() => Task.FromResult(Categorias);

        public Task<CategoriaModel> ObterAsync(int id) => Task.FromResult(Categoria!);

        public Task<ServiceResult> SalvarAsync(CategoriaModel categoria)
        {
            UltimoSalvo = categoria;
            return Task.FromResult(ServiceResult.Ok());
        }

        public Task<ServiceResult> ExcluirAsync(int id)
        {
            UltimoIdExcluido = id;
            return Task.FromResult(ExcluirResultado);
        }
    }

    private sealed class ProdutoServiceFalso : IProdutoService
    {
        public ProdutoModel? UltimoSalvo { get; private set; }

        public Task<IReadOnlyList<ProdutoModel>> ListarAsync() =>
            Task.FromResult<IReadOnlyList<ProdutoModel>>(Array.Empty<ProdutoModel>());

        public Task<ProdutoModel> ObterAsync(int id) => Task.FromResult<ProdutoModel>(null!);

        public Task<IReadOnlyList<CategoriaModel>> ListarCategoriasAsync() =>
            Task.FromResult<IReadOnlyList<CategoriaModel>>(Array.Empty<CategoriaModel>());

        public Task<ServiceResult> SalvarAsync(ProdutoModel produto)
        {
            UltimoSalvo = produto;
            return Task.FromResult(ServiceResult.Ok());
        }

        public Task<ServiceResult> ExcluirAsync(int id) => Task.FromResult(ServiceResult.Ok());
    }

    private sealed class EnderecoServiceFalso : IEnderecoService
    {
        public EnderecoModel? UltimoSalvo { get; private set; }

        public Task<IReadOnlyList<EnderecoModel>> ListarAsync(int clienteId) =>
            Task.FromResult<IReadOnlyList<EnderecoModel>>(Array.Empty<EnderecoModel>());

        public Task<ClienteModel> ObterClienteAsync(int clienteId) =>
            Task.FromResult<ClienteModel>(null!);

        public Task<EnderecoModel> ObterAsync(int clienteId, int enderecoId) =>
            Task.FromResult<EnderecoModel>(null!);

        public Task<ServiceResult> SalvarAsync(int clienteId, EnderecoModel endereco)
        {
            UltimoSalvo = endereco;
            return Task.FromResult(ServiceResult.Ok());
        }

        public Task<ServiceResult> ExcluirAsync(int clienteId, int enderecoId) =>
            Task.FromResult(ServiceResult.Ok());

        public string NormalizarCep(string cep) => cep;
    }

    private sealed class ClienteServiceFalso : IClienteService
    {
        public ClienteModel? UltimoSalvo { get; private set; }

        public bool? UltimaInclusao { get; private set; }

        public Task<IReadOnlyList<ClienteModel>> ListarAsync() =>
            Task.FromResult<IReadOnlyList<ClienteModel>>(Array.Empty<ClienteModel>());

        public Task<ClienteModel> ObterAsync(int id) => Task.FromResult<ClienteModel>(null!);

        public Task<ServiceResult> SalvarAsync(ClienteModel cliente, bool inclusao)
        {
            UltimoSalvo = cliente;
            UltimaInclusao = inclusao;
            return Task.FromResult(ServiceResult.Ok());
        }

        public Task<ServiceResult> ExcluirAsync(int id) => Task.FromResult(ServiceResult.Ok());
    }

    private sealed class DashboardServiceFalso : IDashboardService
    {
        public int ChamadasObterAsync { get; private set; }

        public DashboardPeriodo UltimoPeriodo { get; private set; }

        public DateTime? UltimaInicial { get; private set; }

        public DateTime? UltimaFinal { get; private set; }

        public DashboardIntervalo ObterIntervalo(
            DashboardPeriodo periodo,
            DateTime? dataInicial = null,
            DateTime? dataFinal = null) => throw new NotSupportedException();

        public Task<DashboardData> ObterAsync(
            DashboardPeriodo periodo,
            DateTime? dataInicial = null,
            DateTime? dataFinal = null)
        {
            ChamadasObterAsync++;
            UltimoPeriodo = periodo;
            UltimaInicial = dataInicial;
            UltimaFinal = dataFinal;
            return Task.FromResult(new DashboardData());
        }
    }

    private sealed class PedidoServiceFalso : IPedidoService
    {
        public int ClienteId { get; private set; }

        public DateTime? Previsao { get; private set; }

        public IReadOnlyList<CriarPedidoItemRequest>? Itens { get; private set; }

        public Task<IReadOnlyList<PedidoModel>> ListarAsync() => throw new NotSupportedException();

        public Task<IReadOnlyList<PedidoModel>> ListarPorClienteAsync(int clienteId) => throw new NotSupportedException();

        public Task<PedidoModel> ObterAsync(int id) => throw new NotSupportedException();

        public Task<ServiceResult<PedidoModel>> CriarOuObterAbertoAsync(
            int clienteId,
            DateTime? dataPrevisaoEntrega) => throw new NotSupportedException();

        public Task<ServiceResult<PedidoModel>> CriarOuObterAbertoAsync(
            int clienteId,
            DateTime? dataPrevisaoEntrega,
            IReadOnlyList<CriarPedidoItemRequest> itens)
        {
            ClienteId = clienteId;
            Previsao = dataPrevisaoEntrega;
            Itens = itens;
            return Task.FromResult(ServiceResult<PedidoModel>.Ok(
                new PedidoModel { IdPedido = 7, IdCliente = clienteId }));
        }

        public Task<ServiceResult> AtualizarPrevisaoEntregaAsync(int id, DateTime? dataPrevisaoEntrega) =>
            throw new NotSupportedException();

        public Task<ServiceResult> ExcluirAsync(int id) => throw new NotSupportedException();

        public Task<ServiceResult> FecharAsync(int id) => throw new NotSupportedException();

        public Task<ServiceResult> EntregarAsync(int idPedido, DateTime? dataEntrega) => throw new NotSupportedException();

        public Task<ServiceResult> ReabrirAsync(int idPedido, string motivo) => throw new NotSupportedException();
    }

}
