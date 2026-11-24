namespace PaperFlow.Models;

public sealed class JobSchedulerDiagnostico
{
    public int JobsBanco { get; init; }
    public int JobDetailsPaperFlow { get; init; }
    public int TriggersRecorrentes { get; init; }
    public int TriggersManuais { get; init; }
    public int FireInstancesAtivas { get; init; }
    public IReadOnlyList<DivergenciaAgendamento> Divergencias { get; init; } = Array.Empty<DivergenciaAgendamento>();
    public IReadOnlyList<TriggerManualDiagnostico> TriggersManuaisDetalhes { get; init; } = Array.Empty<TriggerManualDiagnostico>();
    public IReadOnlyList<string> ErrosConsultas { get; init; } = Array.Empty<string>();

    public IReadOnlyDictionary<string, int> DivergenciasPorCategoria => Divergencias
        .GroupBy(item => item.Categoria)
        .OrderBy(groupo => groupo.Key, StringComparer.Ordinal)
        .ToDictionary(groupo => groupo.Key, groupo => groupo.Count(), StringComparer.Ordinal);
}

public sealed record DivergenciaAgendamento(
    string Categoria,
    int? IdJobAgendado,
    string JobKey,
    string TriggerKey,
    bool ExecucaoAtiva);

public sealed record TriggerManualDiagnostico(
    string TriggerKey,
    string JobKey,
    int? IdJobAgendado,
    bool JobExistenteNoBanco,
    bool ExecucaoAtiva);
