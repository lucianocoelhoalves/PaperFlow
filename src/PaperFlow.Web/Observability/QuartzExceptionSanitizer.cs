using System.Diagnostics;
using Quartz.Diagnostics;

namespace PaperFlow.Observability;

internal sealed class QuartzExceptionSanitizer
{
    private const string MensagemSegura = "quartz error";

    private static readonly Lazy<QuartzExceptionSanitizer> Instancia =
        new(static () => new QuartzExceptionSanitizer());

    private QuartzExceptionSanitizer()
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source =>
                string.Equals(source.Name, QuartzInstrumentation.ActivitySourceName, StringComparison.Ordinal),
            ExceptionRecorder = (_, exception, ref tags) =>
            {
                tags.Clear();
                tags.Add(new("exception.message", MensagemSegura));
                tags.Add(new("exception.stacktrace", string.Empty));
                tags.Add(new("exception.type", exception.GetType().FullName ?? "System.Exception"));
            }
        };

        ActivitySource.AddActivityListener(listener);
    }

    public static QuartzExceptionSanitizer Obter() => Instancia.Value;
}
