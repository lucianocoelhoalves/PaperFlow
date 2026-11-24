using System.Diagnostics;
using OpenTelemetry;

namespace PaperFlow.Observability;

internal sealed class NpgsqlSensitiveDataProcessor : BaseProcessor<Activity>
{
    private const string NpgsqlSourceName = "Npgsql";
    private const string SpanName = "postgresql";

    private static readonly string[] TagsSensiveis =
    [
        "db.query.text",
        "db.stored_procedure.name",
        "db.collection.name",
        "db.namespace",
        "db.npgsql.data_source"
    ];

    public override void OnEnd(Activity data)
    {
        if (!string.Equals(data.Source.Name, NpgsqlSourceName, StringComparison.Ordinal))
        {
            return;
        }

        foreach (var tag in TagsSensiveis)
        {
            data.SetTag(tag, null);
        }

        data.DisplayName = SpanName;
        data.SetStatus(data.Status);
    }
}
