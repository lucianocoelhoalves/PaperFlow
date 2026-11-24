namespace PaperFlow.Services;

public sealed class JobSchedulerSerialization : IDisposable
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public async Task<IDisposable> EnterAsync(CancellationToken cancellationToken = default)
    {
        await _semaphore.WaitAsync(cancellationToken);
        return new Liberacao(_semaphore);
    }

    public void Dispose() => _semaphore.Dispose();

    private sealed class Liberacao : IDisposable
    {
        private readonly SemaphoreSlim _semaphore;
        private int _liberada;

        public Liberacao(SemaphoreSlim semaphore) => _semaphore = semaphore;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _liberada, 1) == 0)
            {
                _semaphore.Release();
            }
        }
    }
}
