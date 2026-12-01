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
    public static TimeZoneInfo FusoHorario { get; } = TimeZoneInfo.FindSystemTimeZoneById(JobConstants.FusoHorario);

    public static DateTime Now => DateTime.SpecifyKind(
        TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, FusoHorario).DateTime,
        DateTimeKind.Unspecified);

    public static DateTimeOffset Agora
    {
        get
        {
            var agora = Now;
            return new DateTimeOffset(agora, FusoHorario.GetUtcOffset(agora));
        }
    }

    public static DateTime Normalize(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Unspecified);

    public static DateTime ParaHorarioLocal(DateTime utc) =>
        DateTime.SpecifyKind(
            TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), FusoHorario),
            DateTimeKind.Unspecified);

    public static DateTime ParaHorarioLocal(DateTimeOffset utc) => ParaHorarioLocal(utc.UtcDateTime);
}
