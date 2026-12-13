namespace BlazorBoilerplate.Core;

/// <summary>
/// 幂等 Behavior：仅对实现 IIdempotentRequest 的 Command 生效。
/// 依赖存储层的原子占位；相同 Key 不同 RequestHash 直接拒绝，并发占位有明确等待/冲突策略。
/// </summary>
public sealed class IdempotencyBehavior<TRequest, TResult>(
    IIdempotencyStore? store = null,
    IdempotencyOptions? options = null)
    : IPipelineBehavior<TRequest, TResult> where TRequest : IRequest<TResult>
{
    public async Task<TResult> InvokeAsync(TRequest request, PipelineDelegate<TResult> next, CancellationToken ct)
    {
        if (store is null || request is not IIdempotentRequest idempotent || !IsCommand())
            return await next(ct);

        var scope = idempotent.Scope;
        var key = idempotent.Key;
        var requestHash = RequestFingerprint.Build(request);
        var record = new IdempotencyEntry
        {
            Scope = scope,
            Key = key,
            RequestType = typeof(TRequest).FullName ?? typeof(TRequest).Name,
            RequestHash = requestHash
        };

        if (!await store.TryAcquireAsync(record, ct))
            return await ReuseOrConflictAsync(scope, key, requestHash, ct);

        try
        {
            var result = await next(ct);
            await store.CompleteAsync(scope, key, result, ct);
            return result;
        }
        catch (Exception ex)
        {
            await store.FailAsync(scope, key, ex.Message, ct);
            throw;
        }
    }

    private async Task<TResult> ReuseOrConflictAsync(string scope, string key, string requestHash, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow + (options?.WaitTimeout ?? TimeSpan.FromSeconds(2));
        var interval = options?.PollInterval ?? TimeSpan.FromMilliseconds(25);

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var existing = await store!.GetAsync(scope, key, ct)
                            ?? throw new IdempotencyConflictException($"幂等记录 {scope}/{key} 占位后不可读");

            if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
                throw new IdempotencyConflictException(
                    $"幂等 Key {scope}/{key} 已用于不同请求内容，拒绝复用结果");

            switch (existing.Status)
            {
                case IdempotencyStatus.Succeeded:
                    return CastResult(existing.Result);
                case IdempotencyStatus.Failed:
                    throw new InvalidOperationException($"幂等请求 {scope}/{key} 上次执行失败：{existing.Error}");
            }

            if (DateTimeOffset.UtcNow >= deadline)
                throw new IdempotencyConflictException($"幂等请求 {scope}/{key} 仍在其它请求中处理，等待超时");

            await Task.Delay(interval, ct);
        }
    }

    private static TResult CastResult(object? value) => value is TResult typed ? typed : default!;

    private static bool IsCommand() => CqrsRequestKind.IsCommand(typeof(TRequest));
}
