namespace BlazorBoilerplate.Cqrs;

/// <summary>自动重试策略抽象；默认不重试任何异常，只有注册策略后才生效。</summary>
public interface IRetryPolicy
{
    int MaxAttempts { get; }

    bool ShouldRetry(RetryContext context);

    TimeSpan GetDelay(RetryContext context);
}

public sealed record RetryContext(
    int Attempt,
    Exception Exception,
    Type RequestType,
    CancellationToken CancellationToken);
