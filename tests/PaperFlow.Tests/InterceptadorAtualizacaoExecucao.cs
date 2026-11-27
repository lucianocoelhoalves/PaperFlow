using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PaperFlow.Models;

namespace PaperFlow.Tests;

internal sealed class InterceptadorAtualizacaoExecucao : DbCommandInterceptor
{
    private readonly TaskCompletionSource _alcancado = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _liberar = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _pausado;

    public Task Alcancado => _alcancado.Task;

    public Exception? Falha { get; init; }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        await PausarSeNecessarioAsync(command, cancellationToken);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await PausarSeNecessarioAsync(command, cancellationToken);
        return result;
    }

    public void Liberar() => _liberar.TrySetResult();

    private async ValueTask PausarSeNecessarioAsync(DbCommand command, CancellationToken cancellationToken)
    {
        var texto = command.CommandText;
        if (!texto.Contains("UPDATE", StringComparison.OrdinalIgnoreCase)
            || !texto.Contains("JobExecucao", StringComparison.Ordinal)
            || Interlocked.Exchange(ref _pausado, 1) != 0)
        {
            return;
        }

        if (Falha != null)
        {
            throw Falha;
        }

        _alcancado.TrySetResult();
        await _liberar.Task.WaitAsync(cancellationToken);
    }
}

internal sealed class InterceptadorFalhaCommit : DbTransactionInterceptor
{
    public Exception Falha { get; init; } = new DbUpdateException("Falha técnica de persistência.");

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction,
        TransactionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromException<InterceptionResult>(Falha);
}

internal sealed class FabricaComInterceptador : IDbContextFactory<PaperFlowContext>
{
    private readonly DbContextOptions<PaperFlowContext> _options;

    public FabricaComInterceptador(DbContextOptions<PaperFlowContext> options, params IInterceptor[] interceptadores)
    {
        _options = new DbContextOptionsBuilder<PaperFlowContext>(options)
            .ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .AddInterceptors(interceptadores)
            .Options;
    }

    public PaperFlowContext CreateDbContext() => new(_options);

    public Task<PaperFlowContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(CreateDbContext());
}
