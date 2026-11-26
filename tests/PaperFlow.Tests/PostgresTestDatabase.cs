using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PaperFlow.Models;

namespace PaperFlow.Tests;

public sealed class PostgresTestDatabase : IAsyncDisposable
{
    private const string PrefixoBanco = "paperflow_it_";

    private readonly string _adminConnectionString;
    private readonly string _nomeBanco;

    private PostgresTestDatabase(string adminConnectionString, string connectionString, string nomeBanco)
    {
        _adminConnectionString = adminConnectionString;
        _nomeBanco = nomeBanco;
        ConnectionString = connectionString;
        Options = new DbContextOptionsBuilder<PaperFlowContext>()
            .UseNpgsql(connectionString, postgres =>
                postgres.MigrationsAssembly(typeof(PaperFlowContext).Assembly.FullName))
            .Options;
        Factory = new TestContextFactory(Options);
    }

    public string ConnectionString { get; }

    public IDbContextFactory<PaperFlowContext> Factory { get; }

    public DbContextOptions<PaperFlowContext> Options { get; }

    public static async Task<PostgresTestDatabase> CreateAsync()
    {
        var configuracao = ObterConfiguracao();
        var nomeBanco = PrefixoBanco + Guid.NewGuid().ToString("N");

        var administrador = new NpgsqlConnectionStringBuilder(configuracao.ConnectionString)
        {
            Database = "postgres",
            Pooling = false
        };

        await using (var conexao = new NpgsqlConnection(administrador.ConnectionString))
        {
            await conexao.OpenAsync();
            await using var comando = new NpgsqlCommand($"CREATE DATABASE \"{nomeBanco}\"", conexao);
            await comando.ExecuteNonQueryAsync();
        }

        var banco = new NpgsqlConnectionStringBuilder(configuracao.ConnectionString)
        {
            Database = nomeBanco,
            Pooling = false,
            MaxPoolSize = 1
        };

        var database = new PostgresTestDatabase(
            administrador.ConnectionString,
            banco.ConnectionString,
            nomeBanco);
        await database.AplicarMigracoesAsync();
        return database;
    }

    public PaperFlowContext CreateContext() => Factory.CreateDbContext();

    public async Task SeedAsync(params object[] entidades)
    {
        await using var context = CreateContext();
        foreach (var entidade in entidades)
        {
            context.Add(entidade);
        }

        await context.SaveChangesAsync();
    }

    public async Task ExecuteSqlAsync(string sql)
    {
        await using var context = CreateContext();
        await context.Database.ExecuteSqlRawAsync(sql);
    }

    public async ValueTask DisposeAsync()
    {
        await using var conexao = new NpgsqlConnection(_adminConnectionString);
        await conexao.OpenAsync();

        await using var encerrar = new NpgsqlCommand(
            $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{_nomeBanco}' AND pid <> pg_backend_pid()",
            conexao);
        await encerrar.ExecuteNonQueryAsync();

        await using var remover = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_nomeBanco}\"", conexao);
        await remover.ExecuteNonQueryAsync();
    }

    private async Task AplicarMigracoesAsync()
    {
        await using var context = CreateContext();
        await context.Database.MigrateAsync();
    }

    private static NpgsqlConnectionStringBuilder ObterConfiguracao()
    {
        var configuracao = Environment.GetEnvironmentVariable("ConnectionStrings__PaperFlowContext");
        if (string.IsNullOrWhiteSpace(configuracao))
        {
            configuracao = MontarConfiguracao();
        }

        var builder = new NpgsqlConnectionStringBuilder(configuracao);
        ValidarLocal(builder);
        return builder;
    }

    private static string MontarConfiguracao()
    {
        var host = Environment.GetEnvironmentVariable("PAPERFLOW_TEST_POSTGRES_HOST");
        var porta = Environment.GetEnvironmentVariable("PAPERFLOW_TEST_POSTGRES_PORT");
        var usuario = Environment.GetEnvironmentVariable("PAPERFLOW_TEST_POSTGRES_USER");
        var senha = Environment.GetEnvironmentVariable("PAPERFLOW_TEST_POSTGRES_PASSWORD");

        if (new[] { host, porta, usuario, senha }.All(valor => !string.IsNullOrWhiteSpace(valor)))
        {
            return new NpgsqlConnectionStringBuilder
            {
                Host = host,
                Port = int.Parse(porta!),
                Username = usuario,
                Password = senha,
                Database = "postgres",
                Pooling = false
            }.ConnectionString;
        }

        var caminho = LocalizarCredenciais();
        if (caminho == null)
        {
            throw new InvalidOperationException(
                "Defina PAPERFLOW_TEST_POSTGRES_HOST, PAPERFLOW_TEST_POSTGRES_PORT, PAPERFLOW_TEST_POSTGRES_USER e PAPERFLOW_TEST_POSTGRES_PASSWORD, ou ConnectionStrings__PaperFlowContext, para executar testes PostgreSQL reais.");
        }

        var valores = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var linha in File.ReadAllLines(caminho))
        {
            var separador = linha.IndexOf('=');
            if (separador < 0)
            {
                separador = linha.IndexOf(':');
            }

            if (separador <= 0)
            {
                continue;
            }

            var chave = linha[..separador].Trim();
            var valor = linha[(separador + 1)..].Trim().Trim('"', '\'');
            valores[chave] = valor;
        }

        return new NpgsqlConnectionStringBuilder
        {
            Host = ObterValor(valores, "Host"),
            Port = int.Parse(ObterValor(valores, "Port")),
            Username = ObterValor(valores, "Username"),
            Password = ObterValor(valores, "Password"),
            Database = "postgres",
            Pooling = false
        }.ConnectionString;
    }

    private static string ObterValor(IReadOnlyDictionary<string, string> valores, string chave)
    {
        if (!valores.TryGetValue(chave, out var valor) || string.IsNullOrWhiteSpace(valor))
        {
            throw new InvalidOperationException($"Credencial PostgreSQL ausente: {chave}.");
        }

        return valor;
    }

    private static string? LocalizarCredenciais([CallerFilePath] string caminhoCodigo = "")
    {
        var diretorio = string.IsNullOrWhiteSpace(caminhoCodigo)
            ? new DirectoryInfo(Directory.GetCurrentDirectory())
            : new DirectoryInfo(Path.GetDirectoryName(caminhoCodigo)!);

        while (diretorio != null)
        {
            var candidato = Path.Combine(diretorio.FullName, "credencialPostgreSQL.txt");
            if (File.Exists(candidato))
            {
                return candidato;
            }

            diretorio = diretorio.Parent;
        }

        return null;
    }

    private static void ValidarLocal(NpgsqlConnectionStringBuilder builder)
    {
        var host = (builder.Host ?? string.Empty).Trim();
        var permitido = host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals("127.0.0.1", StringComparison.Ordinal)
            || host.Equals("::1", StringComparison.Ordinal)
            || host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);

        if (!permitido)
        {
            throw new InvalidOperationException(
                "Testes PostgreSQL reais exigem host local; não é permitido acessar servidores remotos.");
        }
    }

    private sealed class TestContextFactory : IDbContextFactory<PaperFlowContext>
    {
        private readonly DbContextOptions<PaperFlowContext> _options;

        public TestContextFactory(DbContextOptions<PaperFlowContext> options) => _options = options;

        public PaperFlowContext CreateDbContext() => new(_options);

        public Task<PaperFlowContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }
}
