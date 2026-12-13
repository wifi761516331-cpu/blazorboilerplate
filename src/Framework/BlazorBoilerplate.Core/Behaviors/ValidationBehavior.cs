using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.DependencyInjection;

namespace BlazorBoilerplate.Core;

/// <summary>
/// CQRS 请求校验 Behavior：在进入业务 Handler 与事务边界之前自动执行：
/// <list type="number">
/// <item>标准 .NET <c>DataAnnotations</c> 属性校验（<c>[Required]</c> / <c>[StringLength]</c> / <c>[Range]</c> 等）；</item>
/// <item>DI 中注册的全部 <see cref="IRequestValidator{TRequest}"/> 自定义异步校验器。</item>
/// </list>
/// 任一失败即抛出 <see cref="CqrsValidationException"/>（由全局异常中间件映射为 HTTP 400）。
/// </summary>
public sealed class ValidationBehavior<TRequest, TResult>(IServiceProvider services)
    : IPipelineBehavior<TRequest, TResult> where TRequest : IRequest<TResult>
{
    public async Task<TResult> InvokeAsync(TRequest request, PipelineDelegate<TResult> next, CancellationToken ct)
    {
        Dictionary<string, List<string>>? errors = null;

        // 1. DataAnnotations 校验
        var validationResults = new List<ValidationResult>();
        var context = new ValidationContext(request, services, items: null);
        if (!Validator.TryValidateObject(request, context, validationResults, validateAllProperties: true))
        {
            errors = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var vr in validationResults)
            {
                var msg = string.IsNullOrWhiteSpace(vr.ErrorMessage) ? "参数格式不正确" : vr.ErrorMessage;
                var members = vr.MemberNames.Any() ? vr.MemberNames : ["$"];
                foreach (var member in members)
                {
                    if (!errors.TryGetValue(member, out var list))
                        errors[member] = list = [];
                    list.Add(msg);
                }
            }
        }

        // 2. 自定义 IRequestValidator<TRequest> 校验
        var validators = services.GetServices<IRequestValidator<TRequest>>();
        foreach (var validator in validators)
        {
            var customErrors = await validator.ValidateAsync(request, ct);
            if (customErrors.Count == 0)
                continue;

            errors ??= new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var (field, messages) in customErrors)
            {
                if (messages.Length == 0) continue;
                if (!errors.TryGetValue(field, out var list))
                    errors[field] = list = [];
                list.AddRange(messages);
            }
        }

        if (errors is { Count: > 0 })
        {
            var finalized = errors.ToDictionary(
                kv => kv.Key,
                kv => kv.Value.Distinct().ToArray(),
                StringComparer.OrdinalIgnoreCase);
            throw new CqrsValidationException(finalized);
        }

        return await next(ct);
    }
}

