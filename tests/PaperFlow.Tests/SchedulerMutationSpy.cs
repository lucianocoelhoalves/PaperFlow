using System.Collections.Concurrent;
using System.Reflection;
using Quartz;

namespace PaperFlow.Tests;

public class SchedulerMutationSpy : DispatchProxy
{
    private static readonly TimeSpan TempoLimitePorta = TimeSpan.FromSeconds(10);
    private static readonly HashSet<string> MetodosComMutacao = new(StringComparer.Ordinal)
    {
        "AddJob",
        "ScheduleJob",
        "ScheduleJobs",
        "RescheduleJob",
        "PauseTrigger",
        "ResumeTrigger",
        "PauseTriggers",
        "ResumeTriggers",
        "PauseJob",
        "ResumeJob",
        "PauseJobs",
        "ResumeJobs",
        "UnscheduleJob",
        "DeleteJob",
        "TriggerJob",
        "TriggerJobs",
        "Clear"
    };

    private readonly ConcurrentDictionary<string, int> _chamadas = new();
    private IScheduler _destino = null!;
    private int _mutacoesAtivas;
    private int _maximoMutacoesConcorrentes;
    private int _portaConsumida;

    public string? ChaveQueFalha { get; set; }
    public string? MetodoQueFalha { get; set; }
    public IReadOnlyList<FireInstance>? FireInstancesParaConsulta { get; set; }
    public ManualResetEventSlim? Porta { get; set; }
    public TaskCompletionSource MutacaoIniciada { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int MaximoMutacoesConcorrentes => Volatile.Read(ref _maximoMutacoesConcorrentes);

    public static IScheduler Criar(IScheduler destino, out SchedulerMutationSpy espiao)
    {
        var proxy = DispatchProxy.Create<IScheduler, SchedulerMutationSpy>();
        espiao = (SchedulerMutationSpy)proxy;
        espiao._destino = destino;
        return proxy;
    }

    public int Quantidade(string metodo) => _chamadas.GetValueOrDefault(metodo, 0);

    public int Total => _chamadas.Values.Sum();

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod == null)
        {
            throw new InvalidOperationException("Método do agendador não identificado.");
        }

        var nome = targetMethod.Name;

        if (nome == nameof(IScheduler.QueryFireInstances) && FireInstancesParaConsulta != null)
        {
            var consulta = args?.OfType<FireInstanceQuery>().FirstOrDefault();
            var itens = FireInstancesParaConsulta
                .Where(item => consulta?.TriggerGroup?.IsMatch(item.TriggerKey) ?? true)
                .Where(item => consulta == null || !consulta.State.HasValue || item.State == consulta.State.Value)
                .Skip(consulta?.Skip ?? 0)
                .Take(consulta?.Take ?? int.MaxValue)
                .ToList();
            return new ValueTask<PagedResult<FireInstance>>(
                new PagedResult<FireInstance>(
                    itens,
                    false,
                    consulta?.IncludeTotalCount == true ? itens.Count : null));
        }

        if (MetodosComMutacao.Contains(nome))
        {
            var ativas = Interlocked.Increment(ref _mutacoesAtivas);
            AtualizarMaximo(ativas);

            try
            {
                _chamadas.AddOrUpdate(nome, 1, (_, atual) => atual + 1);

                if (Porta != null && Interlocked.Exchange(ref _portaConsumida, 1) == 0)
                {
                    MutacaoIniciada.TrySetResult();
                    using var prazo = new CancellationTokenSource(TempoLimitePorta);
                    try
                    {
                        Porta.Wait(Timeout.InfiniteTimeSpan, prazo.Token);
                    }
                    catch (OperationCanceledException ex)
                    {
                        throw new TimeoutException(
                            "Tempo limite excedido na barreira de mutação do agendador.",
                            ex);
                    }
                }

                if (DeveFalhar(nome, args))
                {
                    throw new InvalidOperationException("Falha secreta=123");
                }

                return InvokeDestino(targetMethod, args);
            }
            finally
            {
                Interlocked.Decrement(ref _mutacoesAtivas);
            }
        }

        return InvokeDestino(targetMethod, args);
    }

    private object? InvokeDestino(MethodInfo targetMethod, object?[]? args)
    {
        try
        {
            return targetMethod.Invoke(_destino, args ?? Array.Empty<object?>());
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            throw ex.InnerException;
        }
    }

    private void AtualizarMaximo(int atual)
    {
        var maximo = Volatile.Read(ref _maximoMutacoesConcorrentes);
        while (atual > maximo)
        {
            var observado = Interlocked.CompareExchange(ref _maximoMutacoesConcorrentes, atual, maximo);
            if (observado == maximo)
            {
                return;
            }

            maximo = observado;
        }
    }

    private bool DeveFalhar(string metodo, object?[]? args) =>
        string.Equals(metodo, MetodoQueFalha, StringComparison.Ordinal) &&
        (ChaveQueFalha == null ||
         args?.Any(arg => string.Equals(arg?.ToString(), ChaveQueFalha, StringComparison.Ordinal)) == true);
}
