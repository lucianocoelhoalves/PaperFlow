using Npgsql;

namespace PaperFlow.Observability;

public static class ExceptionLogging
{
    public static (string ExceptionType, string DatabaseExceptionType, string SqlState) ObterCampos(
        Exception exception)
    {
        var exceptionType = exception.GetType().FullName ?? "System.Exception";
        var pendentes = new Stack<Exception>();
        var visitados = new HashSet<Exception>();

        pendentes.Push(exception);

        while (pendentes.Count > 0)
        {
            var atual = pendentes.Pop();
            if (!visitados.Add(atual))
            {
                continue;
            }

            if (atual is PostgresException postgresException)
            {
                return (
                    exceptionType,
                    postgresException.GetType().FullName ?? "Npgsql.PostgresException",
                    postgresException.SqlState ?? string.Empty);
            }

            if (atual.InnerException != null)
            {
                pendentes.Push(atual.InnerException);
            }

            if (atual is AggregateException aggregateException)
            {
                foreach (var interna in aggregateException.InnerExceptions)
                {
                    pendentes.Push(interna);
                }
            }
        }

        return (exceptionType, string.Empty, string.Empty);
    }
}
