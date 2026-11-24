using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace PaperFlow.Observability;

public static class SmtpInstrumentation
{
    public const string ActivitySourceName = "PaperFlow.Smtp";
    public const string MeterName = "PaperFlow.Smtp";
    public const string OperationName = "PaperFlow.Smtp.Send";
    public const string OperationTagName = "smtp.operation";
    public const string SendOperation = "send";
    public const string ResultTagName = "smtp.result";
    public const string ErrorTypeTagName = "error.type";

    public const string ResultSuccess = "success";
    public const string ResultFailure = "failure";
    public const string ResultInvalidConfiguration = "invalid_configuration";
    public const string ResultInvalidRecipient = "invalid_recipient";

    public static readonly string[] AllowedTagKeys =
    [
        OperationTagName,
        ResultTagName,
        ErrorTypeTagName
    ];

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName);
    public static readonly Meter Meter = new(MeterName);

    public const string AttemptsInstrumentName = "paperflow.smtp.send.attempts";
    public const string DurationInstrumentName = "paperflow.smtp.send.duration";

    private static readonly Counter<long> Attempts =
        Meter.CreateCounter<long>(AttemptsInstrumentName);

    private static readonly Histogram<double> Duration =
        Meter.CreateHistogram<double>(DurationInstrumentName, unit: "s");

    public static void RegistrarTentativa(string resultado, string tipoErro = null)
    {
        var tags = CriarTags(resultado, tipoErro);
        Attempts.Add(1, tags);
    }

    public static void RegistrarDuracao(double segundos, string resultado, string tipoErro = null)
    {
        var tags = CriarTags(resultado, tipoErro);
        Duration.Record(segundos, tags);
    }

    private static TagList CriarTags(string resultado, string tipoErro)
    {
        var tags = new TagList
        {
            { OperationTagName, SendOperation },
            { ResultTagName, resultado }
        };

        if (!string.IsNullOrWhiteSpace(tipoErro))
        {
            tags.Add(ErrorTypeTagName, tipoErro);
        }

        return tags;
    }
}
