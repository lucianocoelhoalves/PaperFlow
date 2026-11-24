using System.Diagnostics;
using OpenTelemetry;

namespace PaperFlow.Observability;

internal sealed class SmtpSensitiveDataProcessor : BaseProcessor<Activity>
{
    private static readonly HashSet<string> TagsPermitidas =
        new(SmtpInstrumentation.AllowedTagKeys, StringComparer.Ordinal);

    public override void OnEnd(Activity data)
    {
        if (!string.Equals(
                data.Source.Name,
                SmtpInstrumentation.ActivitySourceName,
                StringComparison.Ordinal))
        {
            return;
        }

        foreach (var tag in data.TagObjects.ToArray())
        {
            if (!TagsPermitidas.Contains(tag.Key))
            {
                data.SetTag(tag.Key, null);
            }
        }

        data.SetStatus(data.Status);
    }
}
