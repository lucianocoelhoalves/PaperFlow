namespace PaperFlow.Models;

public sealed class JobSchedulerReparo
{
    public int JobsAnalisados { get; init; }
    public int JobsCriadosOuCorrigidos { get; init; }
    public int TriggersCriadasOuCorrigidas { get; init; }
    public int RecursosConsistentes { get; init; }
    public int ItensPendentesPorExecucao { get; init; }
    public int FalhasPorItem { get; init; }
    public int RecursosOrfaosIdentificados { get; init; }
    public int RecursosRemovidos { get; init; }
    public int RecursosOrfaosPendentesPorExecucao { get; init; }
    public int RecursosOrfaosPendentesDePreservacao { get; init; }
    public int FalhasNaLimpeza { get; init; }
    public IReadOnlyList<ItemReparoAgendamento> Itens { get; init; } = Array.Empty<ItemReparoAgendamento>();
    public IReadOnlyList<ItemLimpezaAgendamento> ItensLimpeza { get; init; } = Array.Empty<ItemLimpezaAgendamento>();
    public IReadOnlyList<string> ErrosConsultas { get; init; } = Array.Empty<string>();

    public bool Sucesso =>
        ErrosConsultas.Count == 0 &&
        ItensPendentesPorExecucao == 0 &&
        FalhasPorItem == 0 &&
        RecursosOrfaosPendentesPorExecucao == 0 &&
        RecursosOrfaosPendentesDePreservacao == 0 &&
        FalhasNaLimpeza == 0;
}

public sealed record ItemReparoAgendamento(
    int IdJobAgendado,
    string Situacao,
    IReadOnlyList<string> Divergencias,
    IReadOnlyList<string> Operacoes,
    string Motivo);

public sealed record ItemLimpezaAgendamento(
    string Tipo,
    string Chave,
    int? IdJobAgendado,
    string Situacao,
    IReadOnlyList<string> Operacoes,
    string Motivo,
    bool ExecucaoAtiva);
