namespace BlazorBoilerplate.Cqrs;

/// <summary>
/// 默认可配置的指数退避策略：RetryableExceptions 为空时不重试任何异常。
/// </summary>
public sealed class ExponentialRetryPolicy : IRetryPolicy
{
    public int MaxAttempts { get; init; } = 3;

    public TimeSpan BaseDelay { get; init; } = TimeSpan.FromMilliseconds(100);

    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>只有命中这些异常类型（含子类）才重试。</summary>
    public IReadOnlyCollection<Type> RetryableExceptions { get; init; } = Array.Empty<Type>();

    public bool ShouldRetry(RetryContext context) =>
        !context.CancellationToken.IsCancellationRequested &&
        context.Exception is not OperationCanceledException &&
        RetryableExceptions.Any(type => type.IsInstanceOfType(context.Exception));

    public TimeSpan GetDelay(RetryContext context)
    {
        var exponent = Math.Min(Math.Max(context.Attempt - 1, 0), 10);
        var milliseconds = Math.Min(
            BaseDelay.TotalMilliseconds * Math.Pow(2, exponent),
            MaxDelay.TotalMilliseconds);
        return TimeSpan.FromMilliseconds(milliseconds);
    }
}
