namespace SsuBench.Services;

public sealed record ServiceResult<T>(bool Success, string Code, string Message, T? Value)
{
    public static ServiceResult<T> Ok(T value) => new(true, "ok", "OK", value);
    public static ServiceResult<T> Fail(string code, string message) => new(false, code, message, default);
}
