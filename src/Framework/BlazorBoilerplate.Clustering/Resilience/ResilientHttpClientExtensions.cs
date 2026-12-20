using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace BlazorBoilerplate.Clustering;

/// <summary>
/// 跨服务同步 HTTP 调用弹性治理扩展（基于官方 Microsoft.Extensions.Http.Resilience / Polly v8）：
/// 统一装配「总超时 → 指数退避重试（含抖动） → 熔断器 → 单次尝试超时」四层保护。
/// </summary>
public static class ResilientHttpClientExtensions
{
    /// <summary>
    /// 为指定 <see cref="IHttpClientBuilder"/> 挂载平台标准弹性策略。
    /// </summary>
    /// <param name="builder">HTTP 客户端构造器。</param>
    /// <param name="configuration">宿主配置（读取 <c>Resilience</c> 配置节）。</param>
    /// <param name="disableRetryForUnsafeMethods">
    /// 是否对非幂等方法（如 POST）禁用自动重试，防止文件上传或写操作重复提交（默认 <c>true</c>）。
    /// </param>
    /// <param name="totalTimeoutOverride">可选覆盖总请求超时（例如大文件代理通道需更长超时）。</param>
    public static IHttpClientBuilder AddPlatformResilience(
        this IHttpClientBuilder builder,
        IConfiguration configuration,
        bool disableRetryForUnsafeMethods = true,
        TimeSpan? totalTimeoutOverride = null)
    {
        var opts = configuration.GetSection(ResilienceOptions.SectionName).Get<ResilienceOptions>()
            ?? new ResilienceOptions();

        builder.AddStandardResilienceHandler(resilience =>
        {
            var attemptTimeout = TimeSpan.FromSeconds(Math.Clamp(opts.AttemptTimeoutSeconds, 1, 300));
            var totalTimeout = totalTimeoutOverride
                ?? TimeSpan.FromSeconds(Math.Clamp(opts.TotalRequestTimeoutSeconds, (int)attemptTimeout.TotalSeconds, 600));

            resilience.TotalRequestTimeout.Timeout = totalTimeout;
            resilience.AttemptTimeout.Timeout = attemptTimeout;

            resilience.Retry.MaxRetryAttempts = Math.Clamp(opts.MaxRetryAttempts, 0, 10);
            resilience.Retry.Delay = TimeSpan.FromMilliseconds(Math.Clamp(opts.RetryDelayMs, 50, 10000));
            resilience.Retry.BackoffType = DelayBackoffType.Exponential;
            resilience.Retry.UseJitter = true;
            if (disableRetryForUnsafeMethods)
            {
                resilience.Retry.DisableForUnsafeHttpMethods();
            }

            var samplingDuration = TimeSpan.FromSeconds(Math.Clamp(opts.CircuitBreakerSamplingDurationSeconds, (int)(attemptTimeout.TotalSeconds * 2), 600));
            resilience.CircuitBreaker.FailureRatio = Math.Clamp(opts.CircuitBreakerFailureRatio, 0.05, 1.0);
            resilience.CircuitBreaker.MinimumThroughput = Math.Clamp(opts.CircuitBreakerMinimumThroughput, 2, 1000);
            resilience.CircuitBreaker.SamplingDuration = samplingDuration;
            resilience.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(Math.Clamp(opts.CircuitBreakerBreakDurationSeconds, 1, 300));
        });

        return builder;
    }

    /// <summary>
    /// 注册一个带标准弹性治理的命名跨服务 HTTP 客户端（用于微服务间同步 HTTP 调用）。
    /// </summary>
    public static IHttpClientBuilder AddResilientServiceClient(
        this IServiceCollection services,
        string name,
        IConfiguration configuration,
        Action<HttpClient>? configureClient = null,
        bool disableRetryForUnsafeMethods = true)
    {
        var builder = configureClient is null
            ? services.AddHttpClient(name)
            : services.AddHttpClient(name, configureClient);

        return builder.AddPlatformResilience(configuration, disableRetryForUnsafeMethods);
    }
}
