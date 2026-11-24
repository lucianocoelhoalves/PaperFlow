using System.Diagnostics;
using OpenTelemetry;

namespace PaperFlow.Observability;

internal sealed class NpgsqlSensitiveDataProcessor : BaseProcessor<Activity>
{
    private const string NpgsqlSourceName = "Npgsql";
    private const string SpanName = "postgresql";

    private static readonly HashSet<string> TagsPermitidas = new(StringComparer.Ordinal)
    {
        "db.system.name",
        "server.address",
        "server.port",
        "db.npgsql.prepared",
        "db.npgsql.rows",
        "db.operation.name",
        "error.type",
        "db.response.status_code"
    };

    public override void OnEnd(Activity data)
    {
        if (!string.Equals(data.Source.Name, NpgsqlSourceName, StringComparison.Ordinal))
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

        data.DisplayName = SpanName;
        data.SetStatus(data.Status);
    }
}
