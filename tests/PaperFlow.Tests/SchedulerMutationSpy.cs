using System.Collections.Concurrent;
using System.Reflection;
using Quartz;

namespace PaperFlow.Tests;

public class SchedulerMutationSpy : DispatchProxy
{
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

    public string? ChaveQueFalha { get; set; }
    public string? MetodoQueFalha { get; set; }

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
        if (MetodosComMutacao.Contains(nome))
        {
            _chamadas.AddOrUpdate(nome, 1, (_, atual) => atual + 1);

            if (DeveFalhar(nome, args))
            {
                throw new InvalidOperationException("Falha secreta=123");
            }
        }

        try
        {
            return targetMethod.Invoke(_destino, args ?? Array.Empty<object?>());
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            throw ex.InnerException;
        }
    }

    private bool DeveFalhar(string metodo, object?[]? args) =>
        string.Equals(metodo, MetodoQueFalha, StringComparison.Ordinal) &&
        (ChaveQueFalha == null ||
         args?.Any(arg => string.Equals(arg?.ToString(), ChaveQueFalha, StringComparison.Ordinal)) == true);
}
