namespace BlazorBoilerplate.Core;

/// <summary>
/// CQRS 请求校验异常：由 <see cref="ValidationBehavior{TRequest, TResult}"/> 在进入 Handler 之前抛出，
/// 统一映射为 HTTP 400 Bad Request，并携带字段级错误明细。
/// </summary>
public sealed class CqrsValidationException : Exception
{
    public IReadOnlyDictionary<string, string[]> Errors { get; }

    public CqrsValidationException(IReadOnlyDictionary<string, string[]> errors)
        : base(FormatMessage(errors))
    {
        Errors = errors;
    }

    public CqrsValidationException(string field, string message)
        : this(new Dictionary<string, string[]> { [field] = [message] })
    {
    }

    private static string FormatMessage(IReadOnlyDictionary<string, string[]> errors)
    {
        var first = errors.SelectMany(kv => kv.Value).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m));
        return first ?? "请求参数校验失败";
    }
}

