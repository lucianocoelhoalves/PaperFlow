using System.Diagnostics;
using OpenTelemetry;
using Quartz.Diagnostics;

namespace PaperFlow.Observability;

internal sealed class QuartzSensitiveDataProcessor : BaseProcessor<Activity>
{
    private const string ErrorTypeTagName = "error.type";

    private static readonly HashSet<string> TagsPermitidas = new(StringComparer.Ordinal)
    {
        ActivityTags.SchedulerName,
        ActivityTags.JobGroup,
        ActivityTags.TriggerGroup,
        ActivityTags.ExecutionGroup,
        ActivityTags.JobType,
        ActivityTags.JobResult,
        ActivityTags.FiringOrigin,
        ActivityTags.JobStoreOperation,
        ActivityTags.JobStoreLock,
        ActivityTags.JobStoreLockReason,
        ActivityTags.BatchSize,
        ActivityTags.TriggerCount,
        ActivityTags.TriggersFiredOnAcquire,
        ErrorTypeTagName
    };

    public override void OnEnd(Activity data)
    {
        if (!string.Equals(
                data.Source.Name,
                QuartzInstrumentation.ActivitySourceName,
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
