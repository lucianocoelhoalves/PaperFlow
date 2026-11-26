using Microsoft.Extensions.DependencyInjection;
using Quartz;

namespace PaperFlow.Tests;

public class QuartzDisallowConcurrentExecutionTests
{
    private static readonly TimeSpan TempoLimite = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task DoisTriggersMesmoJobKey_ComDisallowConcurrentExecution_NaoSobrepoem()
    {
        var estado = new EstadoConcorrencia();
        var factory = QuartzSchedulerBuilder.Create(quartz =>
        {
            quartz.ConfigureScheduler(options => options.InstanceName = $"PaperFlowTests-{Guid.NewGuid():N}");
            quartz.UseDefaultThreadPool(2);
            quartz.UseInMemoryStore(_ => { });
            quartz.Services.AddSingleton<EstadoConcorrencia>(estado);
            quartz.AddJobType<JobConcorrenciaMesmaChave>();
        }).Build();

        IScheduler? scheduler = null;
        try
        {
            scheduler = await AguardarAsync(factory.GetScheduler(), "obtenção do scheduler");

            var jobKey = new JobKey("concorrencia-mesma-chave", "paperflow-tests");
            var primeiraChave = new TriggerKey("primeiro-disparo", "paperflow-tests");
            var segundaChave = new TriggerKey("segundo-disparo", "paperflow-tests");
            var job = JobBuilder.Create<JobConcorrenciaMesmaChave>()
                .WithIdentity(jobKey)
                .StoreDurably()
                .Build();
            var primeiroTrigger = TriggerBuilder.Create()
                .WithIdentity(primeiraChave)
                .ForJob(jobKey)
                .StartNow()
                .Build();

            Assert.True(job.ConcurrentExecutionDisallowed);
            Assert.Equal(jobKey, primeiroTrigger.JobKey);

            await AguardarAsync(scheduler.ScheduleJob(job, primeiroTrigger), "agendamento do primeiro trigger");
            await AguardarAsync(scheduler.Start(), "inicialização do scheduler");
            await AguardarAsync(estado.PrimeiraIniciada, "início da primeira execução");

            Assert.Equal(1, estado.Ativas);
            Assert.Equal(1, estado.Maximo);
            Assert.False(estado.SegundaIniciada.IsCompleted);

            var segundoTrigger = TriggerBuilder.Create()
                .WithIdentity(segundaChave)
                .ForJob(jobKey)
                .StartNow()
                .Build();

            Assert.Equal(jobKey, segundoTrigger.JobKey);
            Assert.NotEqual(primeiraChave, segundaChave);
            await AguardarAsync(
                scheduler.ScheduleJob(segundoTrigger),
                "segundo disparo solicitado com a primeira execução ativa");

            Assert.Equal(1, estado.Ativas);
            Assert.Equal(1, estado.Maximo);
            Assert.False(estado.SegundaIniciada.IsCompleted);

            estado.Liberar();

            await AguardarAsync(estado.SegundaIniciada, "início da segunda execução após liberação");
            await AguardarAsync(estado.TodasConcluidas, "conclusão das duas execuções");

            Assert.Equal(1, estado.Maximo);
            Assert.Equal(2, estado.Concluidas);
            Assert.Equal(0, estado.Ativas);
        }
        finally
        {
            estado.Liberar();
            if (scheduler != null)
            {
                await AguardarAsync(scheduler.Shutdown(false), "encerramento do scheduler");
            }

            await AguardarAsync(factory.DisposeAsync().AsTask(), "descarte da fábrica do scheduler");
        }
    }

    private static async Task<T> AguardarAsync<T>(Task<T> tarefa, string operacao)
    {
        try
        {
            return await tarefa.WaitAsync(TempoLimite);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"Tempo limite excedido ao aguardar {operacao}.", ex);
        }
    }

    private static async Task AguardarAsync(Task tarefa, string operacao)
    {
        try
        {
            await tarefa.WaitAsync(TempoLimite);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"Tempo limite excedido ao aguardar {operacao}.", ex);
        }
    }

    private static async Task<T> AguardarAsync<T>(ValueTask<T> tarefa, string operacao)
    {
        try
        {
            return await tarefa.AsTask().WaitAsync(TempoLimite);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"Tempo limite excedido ao aguardar {operacao}.", ex);
        }
    }

    private static async Task AguardarAsync(ValueTask tarefa, string operacao)
    {
        try
        {
            await tarefa.AsTask().WaitAsync(TempoLimite);
        }
        catch (TimeoutException ex)
        {
            throw new TimeoutException($"Tempo limite excedido ao aguardar {operacao}.", ex);
        }
    }

    internal sealed class EstadoConcorrencia
    {
        private readonly TaskCompletionSource _primeiraIniciada = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _segundaIniciada = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _todasConcluidas = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _liberar = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _ativas;
        private int _maximo;
        private int _ordem;
        private int _concluidas;

        public Task PrimeiraIniciada => _primeiraIniciada.Task;
        public Task SegundaIniciada => _segundaIniciada.Task;
        public Task TodasConcluidas => _todasConcluidas.Task;
        public Task Porta => _liberar.Task;
        public int Ativas => Volatile.Read(ref _ativas);
        public int Maximo => Volatile.Read(ref _maximo);
        public int Concluidas => Volatile.Read(ref _concluidas);

        public int Entrar()
        {
            var ordem = Interlocked.Increment(ref _ordem);
            var ativas = Interlocked.Increment(ref _ativas);
            AtualizarMaximo(ativas);

            if (ordem == 1)
            {
                _primeiraIniciada.TrySetResult();
            }

            if (ordem == 2)
            {
                _segundaIniciada.TrySetResult();
            }

            return ordem;
        }

        public void Sair()
        {
            Interlocked.Decrement(ref _ativas);
            if (Interlocked.Increment(ref _concluidas) >= 2)
            {
                _todasConcluidas.TrySetResult();
            }
        }

        public void Liberar() => _liberar.TrySetResult();

        private void AtualizarMaximo(int ativas)
        {
            var atual = Volatile.Read(ref _maximo);
            while (ativas > atual)
            {
                var observado = Interlocked.CompareExchange(ref _maximo, ativas, atual);
                if (observado == atual)
                {
                    return;
                }

                atual = observado;
            }
        }
    }

    [DisallowConcurrentExecution]
    internal sealed class JobConcorrenciaMesmaChave : IJob
    {
        private readonly EstadoConcorrencia _estado;

        public JobConcorrenciaMesmaChave(EstadoConcorrencia estado) => _estado = estado;

        public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
        {
            _estado.Entrar();
            try
            {
                await _estado.Porta.WaitAsync(cancellationToken);
            }
            finally
            {
                _estado.Sair();
            }
        }
    }
}
