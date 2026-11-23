namespace PaperFlow.Services;

public static class JobConstants
{
    public const string JobGroup = "paperflow-jobs";
    public const string TriggerGroup = "paperflow-triggers";
    public const string JobNamePrefix = "movimento-pedidos-";
    public const string IdJobAgendadoKey = "idJobAgendado";
    public const string OrigemKey = "origem";

    public static string NomeJob(int idJobAgendado) => $"{JobNamePrefix}{idJobAgendado}";
}
