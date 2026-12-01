namespace PaperFlow.Tests;

internal static class AguardarAsyncHelper
{
    private static readonly TimeSpan LimitePadrao = TimeSpan.FromSeconds(10);

    public static async Task AguardarAsync(
        Task tarefa,
        string operacao,
        string prefixo = "Tempo limite excedido")
    {
        try
        {
            await tarefa.WaitAsync(LimitePadrao);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"{prefixo} ao aguardar {operacao}.", ex);
        }
    }

    public static async Task<T> AguardarAsync<T>(
        Task<T> tarefa,
        string operacao,
        string prefixo = "Tempo limite excedido")
    {
        try
        {
            return await tarefa.WaitAsync(LimitePadrao);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"{prefixo} ao aguardar {operacao}.", ex);
        }
    }

    public static Task AguardarAsync(
        ValueTask tarefa,
        string operacao,
        string prefixo = "Tempo limite excedido") =>
        AguardarAsync(tarefa.AsTask(), operacao, prefixo);

    public static Task<T> AguardarAsync<T>(
        ValueTask<T> tarefa,
        string operacao,
        string prefixo = "Tempo limite excedido") =>
        AguardarAsync(tarefa.AsTask(), operacao, prefixo);
}
