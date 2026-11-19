namespace PaperFlow.Services;

public class ApiResult
{
    public bool Success { get; set; }
    public string Message { get; set; }
    public IDictionary<string, string[]> Errors { get; set; } = new Dictionary<string, string[]>();
}

public class ApiResult<T> : ApiResult
{
    public T Value { get; set; }
}

public static class ApiResultExtensions
{
    public static ApiResult ToApiResult(this ServiceResult resultado) => new()
    {
        Success = resultado.Success,
        Message = resultado.Message,
        Errors = resultado.Errors ?? new Dictionary<string, string[]>()
    };

    public static ApiResult<T> ToApiResult<T>(this ServiceResult<T> resultado) => new()
    {
        Success = resultado.Success,
        Message = resultado.Message,
        Errors = resultado.Errors ?? new Dictionary<string, string[]>(),
        Value = resultado.Value
    };

    public static ServiceResult ToServiceResult(this ApiResult resultado) =>
        ServiceResult.FromApi(resultado.Success, resultado.Message, resultado.Errors);

    public static ServiceResult<T> ToServiceResult<T>(this ApiResult<T> resultado) =>
        ServiceResult<T>.FromApi(resultado.Success, resultado.Value, resultado.Message, resultado.Errors);
}
