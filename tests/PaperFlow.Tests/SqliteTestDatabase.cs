using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PaperFlow.Models;

namespace PaperFlow.Tests;

public sealed class SqliteTestDatabase : IAsyncDisposable
{
    private readonly SqliteConnection _conexaoManifestacao;

    public SqliteTestDatabase()
    {
        var connectionString = $"Data Source=PaperFlowTestes-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        _conexaoManifestacao = new SqliteConnection(connectionString);
        _conexaoManifestacao.Open();

        Options = new DbContextOptionsBuilder<PaperFlowContext>()
            .UseSqlite(connectionString)
            .Options;

        Factory = new TestContextFactory(Options);

        using var context = Factory.CreateDbContext();
        var script = context.Database.GenerateCreateScript()
            .Replace("LOCALTIMESTAMP", "CURRENT_TIMESTAMP", StringComparison.Ordinal);
        context.Database.ExecuteSqlRaw(script);
    }

    public IDbContextFactory<PaperFlowContext> Factory { get; }

    public DbContextOptions<PaperFlowContext> Options { get; }

    public PaperFlowContext CreateContext() => Factory.CreateDbContext();

    public async Task SeedAsync(params object[] entities)
    {
        await using var context = CreateContext();
        foreach (var entity in entities)
        {
            context.Add(entity);
        }

        await context.SaveChangesAsync();
    }

    public async Task ExecuteSqlAsync(string sql)
    {
        await using var context = CreateContext();
        await context.Database.ExecuteSqlRawAsync(sql);
    }

    public ValueTask DisposeAsync() => _conexaoManifestacao.DisposeAsync();

    private sealed class TestContextFactory : IDbContextFactory<PaperFlowContext>
    {
        private readonly DbContextOptions<PaperFlowContext> _options;

        public TestContextFactory(DbContextOptions<PaperFlowContext> options) => _options = options;

        public PaperFlowContext CreateDbContext() => new(_options);

        public Task<PaperFlowContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }
}
