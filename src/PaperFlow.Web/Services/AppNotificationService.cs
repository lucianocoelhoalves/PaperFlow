using Radzen;

namespace PaperFlow.Services;

public interface IAppNotificationService
{
    void Success(string detail, string summary = "Sucesso");
    void Error(string detail, string summary = "Erro");
    void Warning(string detail, string summary = "Atenção");
    void Info(string detail, string summary = "Informação");
    void Resultado(ServiceResult resultado, string summarySucesso = "Sucesso");
}

public sealed class AppNotificationService : IAppNotificationService
{
    private const int DuracaoPadrao = 5000;
    private readonly NotificationService _notificationService;

    public AppNotificationService(NotificationService notificationService)
    {
        _notificationService = notificationService;
    }

    public void Success(string detail, string summary = "Sucesso") =>
        Notify(NotificationSeverity.Success, summary, detail);

    public void Error(string detail, string summary = "Erro") =>
        Notify(NotificationSeverity.Error, summary, detail);

    public void Warning(string detail, string summary = "Atenção") =>
        Notify(NotificationSeverity.Warning, summary, detail);

    public void Info(string detail, string summary = "Informação") =>
        Notify(NotificationSeverity.Info, summary, detail);

    public void Resultado(ServiceResult resultado, string summarySucesso = "Sucesso")
    {
        if (resultado.Success)
        {
            Success(resultado.Message ?? "Operação concluída com sucesso.", summarySucesso);
            return;
        }

        if (resultado.Errors.Count > 0)
        {
            Error(resultado.Message ?? "Revise os campos destacados.");
            return;
        }

        Error(resultado.Message ?? "Não foi possível concluir a operação.");
    }

    private void Notify(NotificationSeverity severity, string summary, string detail)
    {
        _notificationService.Notify(new NotificationMessage
        {
            Severity = severity,
            Summary = summary,
            Detail = detail,
            Duration = DuracaoPadrao,
            ShowProgress = true,
            CloseOnClick = true
        });
    }
}
