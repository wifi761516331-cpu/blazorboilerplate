using Microsoft.Extensions.Logging;

namespace BlazorBoilerplate.Core;

/// <summary>
/// 审计 Behavior：记录请求执行结果与耗时，不记录完整 Request 内容。
/// 未注册 IAuditWriter 时直通；审计写入失败策略由 AuditOptions 明确配置，默认抛出而不静默丢弃。
/// </summary>
public sealed class AuditBehavior<TRequest, TResult>(
    ILogger<AuditBehavior<TRequest, TResult>> logger,
    IAuditWriter? writer = null,
    AuditOptions? options = null)
    : IPipelineBehavior<TRequest, TResult> where TRequest : IRequest<TResult>
{
    public async Task<TResult> InvokeAsync(TRequest request, PipelineDelegate<TResult> next, CancellationToken ct)
    {
        if (writer is null)
            return await next(ct);

        var started = DateTimeOffset.UtcNow;
        TResult result;
        try
        {
            result = await next(ct);
        }
        catch (Exception ex)
        {
            var failedEntry = CreateEntry(request, started, DateTimeOffset.UtcNow, succeeded: false, ex);
            var auditFailure = await TryWriteAsync(failedEntry, ct);

            if (auditFailure is not null && (options?.FailureStrategy ?? AuditFailureStrategy.Throw) == AuditFailureStrategy.Throw)
                throw new AggregateException($"{typeof(TRequest).Name} 执行失败且审计写入失败", ex, auditFailure);

            throw;
        }

        // 成功审计写在业务执行之外，失败不会被误判为业务失败并重复写入。
        await WriteAsync(CreateEntry(request, started, DateTimeOffset.UtcNow, succeeded: true, null), ct);
        return result;
    }

    private async Task WriteAsync(AuditEntry entry, CancellationToken ct)
    {
        var failure = await TryWriteAsync(entry, ct);
        if (failure is not null && (options?.FailureStrategy ?? AuditFailureStrategy.Throw) == AuditFailureStrategy.Throw)
            throw failure;
    }

    private async Task<Exception?> TryWriteAsync(AuditEntry entry, CancellationToken ct)
    {
        try
        {
            await writer!.WriteAsync(entry, ct);
            return null;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "审计写入失败：{Request}", typeof(TRequest).Name);
            return ex;
        }
    }

    private static AuditEntry CreateEntry(TRequest request, DateTimeOffset started, DateTimeOffset finished, bool succeeded, Exception? error) =>
        new()
        {
            RequestType = typeof(TRequest).FullName ?? typeof(TRequest).Name,
            StartedAtUtc = started,
            FinishedAtUtc = finished,
            Succeeded = succeeded,
            ExceptionType = error?.GetType().FullName,
            FailureMessage = error?.Message,
            Metadata = new Dictionary<string, object?>
            {
                ["RequestKind"] = GetRequestKind()
            }
        };

    private static string GetRequestKind()
    {
        var type = typeof(TRequest);
        if (typeof(ICommand).IsAssignableFrom(type) ||
            type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICommand<>)))
            return "Command";
        if (type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IQuery<>)))
            return "Query";
        return "Request";
    }
}
