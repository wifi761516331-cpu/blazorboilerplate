namespace BlazorBoilerplate.Cqrs;

/// <summary>
/// CQRS 自定义请求校验器（纯 .NET 契约，可与 DataAnnotations 叠加使用）。
/// 返回键值对：字段名 → 错误消息数组；无错误时返回空字典。
/// </summary>
public interface IRequestValidator<in TRequest>
{
    Task<IReadOnlyDictionary<string, string[]>> ValidateAsync(TRequest request, CancellationToken ct = default);
}

