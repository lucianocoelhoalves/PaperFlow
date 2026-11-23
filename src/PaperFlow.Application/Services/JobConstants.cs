namespace PaperFlow.Services;

public static class JobConstants
{
    public const string JobGroup = "paperflow-jobs";
    public const string TriggerGroup = "paperflow-triggers";
    public const string ManualTriggerGroup = "paperflow-triggers-manual";
    public const string JobNamePrefix = "movimento-pedidos-";
    public const string IdJobAgendadoKey = "idJobAgendado";
    public const string OrigemKey = "origem";
    public const string FusoHorario = "America/Sao_Paulo";

    public static string NomeJob(int idJobAgendado) => $"{JobNamePrefix}{idJobAgendado}";
}
