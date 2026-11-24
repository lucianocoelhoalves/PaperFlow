using System.Diagnostics;

namespace PaperFlow.Observability;

internal sealed class NpgsqlExceptionSanitizer
{
    private const string NpgsqlSourceName = "Npgsql";

    private static readonly Lazy<NpgsqlExceptionSanitizer> Instancia =
        new(static () => new NpgsqlExceptionSanitizer());

    private NpgsqlExceptionSanitizer()
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source =>
                string.Equals(source.Name, NpgsqlSourceName, StringComparison.Ordinal),
            ExceptionRecorder = (_, exception, ref tags) =>
            {
                tags.Clear();
                tags.Add(new("exception.message", "database error"));
                tags.Add(new("exception.stacktrace", string.Empty));
                tags.Add(new("exception.type", exception.GetType().FullName ?? "System.Exception"));
            }
        };

        ActivitySource.AddActivityListener(listener);
    }

    public static NpgsqlExceptionSanitizer Obter() => Instancia.Value;
}
