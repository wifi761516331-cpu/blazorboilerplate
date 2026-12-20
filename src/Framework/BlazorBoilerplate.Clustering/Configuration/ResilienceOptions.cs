namespace BlazorBoilerplate.Clustering;

/// <summary>跨服务同步 HTTP 调用弹性治理配置项（配置节：Resilience）。</summary>
public sealed class ResilienceOptions
{
    public const string SectionName = "Resilience";

    /// <summary>单次请求最大重试次数（默认 3 次，指数退避 + 抖动）。</summary>
    public int MaxRetryAttempts { get; set; } = 3;

    /// <summary>基础重试间隔毫秒数（默认 300ms）。</summary>
    public int RetryDelayMs { get; set; } = 300;

    /// <summary>单次尝试超时秒数（默认 10s）。</summary>
    public int AttemptTimeoutSeconds { get; set; } = 10;

    /// <summary>含重试在内的总请求超时秒数（默认 30s）。</summary>
    public int TotalRequestTimeoutSeconds { get; set; } = 30;

    /// <summary>熔断器触发失败率阈值（0~1，默认 0.5 即 50%）。</summary>
    public double CircuitBreakerFailureRatio { get; set; } = 0.5;

    /// <summary>熔断器采样窗口内最小请求数（默认 10）。</summary>
    public int CircuitBreakerMinimumThroughput { get; set; } = 10;

    /// <summary>熔断器采样时间窗口秒数（默认 30s）。</summary>
    public int CircuitBreakerSamplingDurationSeconds { get; set; } = 30;

    /// <summary>熔断打开后持续阻断的秒数（默认 15s）。</summary>
    public int CircuitBreakerBreakDurationSeconds { get; set; } = 15;
}
