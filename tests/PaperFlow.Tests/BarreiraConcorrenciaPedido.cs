using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace PaperFlow.Tests;

internal sealed class BarreiraConcorrenciaPedido : DbCommandInterceptor, IDisposable
{
    private readonly Func<string, bool> _pausarPrimeiraEscrita;
    private readonly Func<string, bool> _sinalizarSegundaLeitura;
    private readonly int _leiturasParaSinalizar;
    private readonly TaskCompletionSource _primeiraEscrita = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _segundaLeitura = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _segundaLeituraIniciada = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _liberarPrimeiraEscrita = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _prazo;
    private int _escritas;
    private int _leituras;
    private int _leiturasIniciadas;

    public BarreiraConcorrenciaPedido(
        TimeSpan tempoLimite,
        Func<string, bool> pausarPrimeiraEscrita,
        Func<string, bool> sinalizarSegundaLeitura,
        int leiturasParaSinalizar = 2)
    {
        _prazo = new CancellationTokenSource(tempoLimite);
        _pausarPrimeiraEscrita = pausarPrimeiraEscrita;
        _sinalizarSegundaLeitura = sinalizarSegundaLeitura;
        _leiturasParaSinalizar = leiturasParaSinalizar;
    }

    public Task PrimeiraEscritaAlcancada => _primeiraEscrita.Task;

    public Task SegundaLeituraAlcancada => _segundaLeitura.Task;

    public Task SegundaLeituraIniciada => _segundaLeituraIniciada.Task;

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        SinalizarLeituraIniciada(command.CommandText);
        await PausarPrimeiraEscritaAsync(command.CommandText, cancellationToken);
        return result;
    }

    public override DbDataReader ReaderExecuted(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result)
    {
        SinalizarLeitura(command.CommandText);
        return result;
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        SinalizarLeitura(command.CommandText);
        return ValueTask.FromResult(result);
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await PausarPrimeiraEscritaAsync(command.CommandText, cancellationToken);
        return result;
    }

    public void LiberarPrimeiraEscrita() => _liberarPrimeiraEscrita.TrySetResult();

    public void Dispose() => _prazo.Dispose();

    private async ValueTask PausarPrimeiraEscritaAsync(string sql, CancellationToken cancellationToken)
    {
        if (!_pausarPrimeiraEscrita(sql) || Interlocked.Increment(ref _escritas) != 1)
        {
            return;
        }

        _primeiraEscrita.TrySetResult();

        using var ligacao = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _prazo.Token);
        try
        {
            await _liberarPrimeiraEscrita.Task.WaitAsync(ligacao.Token);
        }
        catch (OperationCanceledException ex) when (_prazo.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Tempo limite excedido na barreira de concorrência.", ex);
        }
    }

    private void SinalizarLeitura(string sql)
    {
        if (_sinalizarSegundaLeitura(sql) && Interlocked.Increment(ref _leituras) >= _leiturasParaSinalizar)
        {
            _segundaLeitura.TrySetResult();
        }
    }

    private void SinalizarLeituraIniciada(string sql)
    {
        if (EhSelecaoPedido(sql) && Interlocked.Increment(ref _leiturasIniciadas) >= 2)
        {
            _segundaLeituraIniciada.TrySetResult();
        }
    }

    public static bool EhSelecaoPedido(string sql) =>
        sql.Contains("SELECT", StringComparison.OrdinalIgnoreCase)
        && sql.Contains("FROM \"Pedido\"", StringComparison.Ordinal);

    public static bool EhAtualizacaoDataPedido(string sql) =>
        sql.Contains("UPDATE \"Pedido\"", StringComparison.Ordinal)
        && sql.Contains("\"DataPedido\"", StringComparison.Ordinal);

    public static bool EhAtualizacaoPrevisaoEntrega(string sql) =>
        sql.Contains("UPDATE \"Pedido\"", StringComparison.Ordinal)
        && sql.Contains("\"DataPrevisaoEntrega\"", StringComparison.Ordinal);

    public static bool EhExclusaoPedido(string sql) =>
        sql.Contains("DELETE FROM \"Pedido\"", StringComparison.Ordinal);

    public static bool EhAtualizacaoValorTotal(string sql) =>
        sql.Contains("UPDATE \"Pedido\"", StringComparison.Ordinal)
        && sql.Contains("\"ValorTotal\"", StringComparison.Ordinal);

    public static bool EhSelecaoItensParaTotal(string sql) =>
        sql.Contains("SELECT", StringComparison.OrdinalIgnoreCase)
        && sql.Contains("FROM \"ItemPedido\"", StringComparison.Ordinal)
        && sql.Contains("\"Quantidade\"", StringComparison.Ordinal)
        && sql.Contains("\"ValorUnitario\"", StringComparison.Ordinal);

    public static bool EhExclusaoItem(string sql) =>
        sql.Contains("DELETE FROM \"ItemPedido\"", StringComparison.Ordinal);

    public static bool EhContagemItens(string sql) =>
        sql.Contains("COUNT", StringComparison.OrdinalIgnoreCase)
        && sql.Contains("FROM \"ItemPedido\"", StringComparison.Ordinal);
}

internal sealed class BarreiraDeadlockExclusaoPedidoItem : DbCommandInterceptor, IDisposable
{
    private readonly TaskCompletionSource _escritaItemAlcancada = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _exclusaoPedidoIniciada = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _liberarEscritaItem = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _prazo;
    private int _escritaItemPausada;

    public BarreiraDeadlockExclusaoPedidoItem(TimeSpan tempoLimite) => _prazo = new CancellationTokenSource(tempoLimite);

    public Task EscritaItemAlcancada => _escritaItemAlcancada.Task;

    public Task ExclusaoPedidoIniciada => _exclusaoPedidoIniciada.Task;

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        SinalizarExclusaoPedido(command.CommandText);
        return ValueTask.FromResult(result);
    }

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        await PausarAposEscritaItemAsync(command.CommandText, cancellationToken);
        return result;
    }

    public override async ValueTask<int> NonQueryExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        await PausarAposEscritaItemAsync(command.CommandText, cancellationToken);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        SinalizarExclusaoPedido(command.CommandText);
        return ValueTask.FromResult(result);
    }

    public void LiberarEscritaItem() => _liberarEscritaItem.TrySetResult();

    public void Dispose() => _prazo.Dispose();

    private void SinalizarExclusaoPedido(string sql)
    {
        if (BarreiraConcorrenciaPedido.EhExclusaoPedido(sql))
        {
            _exclusaoPedidoIniciada.TrySetResult();
        }
    }

    private async ValueTask PausarAposEscritaItemAsync(string sql, CancellationToken cancellationToken)
    {
        if (!EhEscritaItem(sql) || Interlocked.Exchange(ref _escritaItemPausada, 1) != 0)
        {
            return;
        }

        _escritaItemAlcancada.TrySetResult();

        using var ligacao = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _prazo.Token);
        try
        {
            await _liberarEscritaItem.Task.WaitAsync(ligacao.Token);
        }
        catch (OperationCanceledException ex) when (_prazo.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Tempo limite excedido na barreira de escrita do item.", ex);
        }
    }

    private static bool EhEscritaItem(string sql) =>
        sql.Contains("INSERT INTO \"ItemPedido\"", StringComparison.Ordinal)
        || sql.Contains("UPDATE \"ItemPedido\"", StringComparison.Ordinal)
        || sql.Contains("DELETE FROM \"ItemPedido\"", StringComparison.Ordinal);
}
