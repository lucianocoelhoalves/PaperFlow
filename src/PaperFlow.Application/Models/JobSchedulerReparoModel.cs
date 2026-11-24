namespace PaperFlow.Models;

public sealed class JobSchedulerReparo
{
    public int JobsAnalisados { get; init; }
    public int JobsCriadosOuCorrigidos { get; init; }
    public int TriggersCriadasOuCorrigidas { get; init; }
    public int RecursosConsistentes { get; init; }
    public int ItensPendentesPorExecucao { get; init; }
    public int FalhasPorItem { get; init; }
    public IReadOnlyList<ItemReparoAgendamento> Itens { get; init; } = Array.Empty<ItemReparoAgendamento>();
    public IReadOnlyList<string> ErrosConsultas { get; init; } = Array.Empty<string>();

    public bool Sucesso =>
        ErrosConsultas.Count == 0 &&
        ItensPendentesPorExecucao == 0 &&
        FalhasPorItem == 0;
}

public sealed record ItemReparoAgendamento(
    int IdJobAgendado,
    string Situacao,
    IReadOnlyList<string> Divergencias,
    IReadOnlyList<string> Operacoes,
    string Motivo);
