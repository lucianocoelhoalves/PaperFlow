namespace PaperFlow.Services;

public class ServiceResult
{
    public bool Success { get; protected init; }
    public string Message { get; protected init; }
    public IDictionary<string, string[]> Errors { get; protected init; } = new Dictionary<string, string[]>();

    public static ServiceResult Ok(string message = null) => new() { Success = true, Message = message };

    public static ServiceResult Fail(string message, IDictionary<string, string[]> errors = null) => new()
    {
        Success = false,
        Message = message,
        Errors = errors ?? new Dictionary<string, string[]>()
    };

    public static ServiceResult FromApi(bool success, string message, IDictionary<string, string[]> errors = null) => new()
    {
        Success = success,
        Message = message,
        Errors = errors ?? new Dictionary<string, string[]>()
    };
}

public class ServiceResult<T> : ServiceResult
{
    public T Value { get; private init; }

    public static ServiceResult<T> Ok(T value, string message = null) => new() { Success = true, Message = message, Value = value };

    public new static ServiceResult<T> Fail(string message, IDictionary<string, string[]> errors = null) => new()
    {
        Success = false,
        Message = message,
        Errors = errors ?? new Dictionary<string, string[]>()
    };

    public static ServiceResult<T> FromApi(bool success, T value, string message, IDictionary<string, string[]> errors = null) => new()
    {
        Success = success,
        Message = message,
        Errors = errors ?? new Dictionary<string, string[]>(),
        Value = value
    };
}

public static class PaperFlowTime
{
    public static DateTime Now => DateTime.SpecifyKind(DateTime.Now, DateTimeKind.Unspecified);

    public static DateTime Normalize(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Unspecified);
}
