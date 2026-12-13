namespace BlazorBoilerplate.Cqrs;

/// <summary>
/// 自动重试 Behavior：注册 IRetryPolicy 后生效。位于事务 Behavior 外层，
/// 每次尝试都重新执行完整管线（含新的事务/工作单元尝试）与事件收集状态。
/// </summary>
public sealed class RetryBehavior<TRequest, TResult>(
    IRetryPolicy? policy = null,
    IDomainEventCollector? collector = null)
    : IPipelineBehavior<TRequest, TResult> where TRequest : IRequest<TResult>
{
    public async Task<TResult> InvokeAsync(TRequest request, PipelineDelegate<TResult> next, CancellationToken ct)
    {
        if (policy is null || policy.MaxAttempts <= 1)
            return await next(ct);

        for (var attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            // 避免复用上一次失败尝试遗留的领域事件状态。
            collector?.Clear();

            try
            {
                return await next(ct);
            }
            catch (Exception ex)
            {
                var context = new RetryContext(attempt, ex, typeof(TRequest), ct);
                if (attempt >= policy.MaxAttempts || !policy.ShouldRetry(context))
                    throw;

                // 写入技术观测标签（供诊断事件读取），不承载业务数据。
                RequestContext.Current?.SetTag("cqrs.attempt", attempt);

                var delay = policy.GetDelay(context);
                if (delay > TimeSpan.Zero)
                    await Task.Delay(delay, ct);
            }
        }
    }
}
