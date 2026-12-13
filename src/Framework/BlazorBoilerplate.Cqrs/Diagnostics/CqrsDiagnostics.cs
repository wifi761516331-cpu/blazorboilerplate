using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BlazorBoilerplate.Cqrs;

/// <summary>诊断事件阶段，对应一次请求执行的关键节点。</summary>
public enum CqrsDiagnosticPhase
{
    /// <summary>请求进入管线（最外层 Behavior 调用前）。</summary>
    RequestStarted,

    /// <summary>Handler 开始执行。</summary>
    HandlerStarted,

    /// <summary>一轮领域事件收集与派发开始。</summary>
    DomainEventDispatchStarted,

    /// <summary>事务即将提交。</summary>
    TransactionCommitting,

    /// <summary>请求成功完成。</summary>
    RequestCompleted,

    /// <summary>请求执行失败（异常向上传播前）。</summary>
    RequestFailed
}

/// <summary>
/// 诊断事件：只携带类型名、耗时、状态等元数据，不包含 Request 实例内容，
/// 因此天然不含密码/令牌等敏感数据。高基数字段（如 RequestId）不应直接用作 Metrics 标签。
/// </summary>
public sealed class CqrsDiagnosticEvent
{
    public required CqrsDiagnosticPhase Phase { get; init; }

    public required string RequestTypeName { get; init; }

    /// <summary>请求执行上下文标识（未启用请求上下文时为 null）。</summary>
    public Guid? RequestId { get; init; }

    public string? CorrelationId { get; init; }

    /// <summary>嵌套深度（未启用请求上下文时为 0）。</summary>
    public int Depth { get; init; }

    public string? HandlerTypeName { get; init; }

    public string? BehaviorTypeName { get; init; }

    /// <summary>执行耗时（RequestCompleted / RequestFailed 阶段有值）。</summary>
    public TimeSpan? Elapsed { get; init; }

    /// <summary>异常类型全名（RequestFailed 阶段）。</summary>
    public string? ExceptionTypeName { get; init; }

    /// <summary>重试次数（第 attempt 次尝试，从 1 开始；来自请求上下文标签）。</summary>
    public int? Attempt { get; init; }

    /// <summary>本轮领域事件数量。</summary>
    public int? EventCount { get; init; }

    /// <summary>领域事件派发轮次（从 1 开始）。</summary>
    public int? EventRound { get; init; }

    public DateTimeOffset OccurredAtUtc { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>诊断观察者：由使用方实现并注册（建议 Singleton），接入日志 / Metrics / OpenTelemetry。</summary>
public interface ICqrsDiagnosticsObserver
{
    void OnEvent(CqrsDiagnosticEvent diagnosticEvent);
}

/// <summary>观察者回调异常策略。</summary>
public enum ObserverFailureStrategy
{
    /// <summary>吞掉回调异常并记录警告；业务执行结果不受影响（默认）。</summary>
    Swallow,

    /// <summary>向上抛出回调异常；仅在诊断本身就是关键能力时使用。</summary>
    Throw
}

/// <summary>诊断扩展配置。</summary>
public sealed class CqrsDiagnosticsOptions
{
    public ObserverFailureStrategy FailureStrategy { get; set; } = ObserverFailureStrategy.Swallow;
}

/// <summary>
/// 诊断事件发布器（Scoped，从当前 Scope 解析观察者）：
/// 回调异常默认吞掉并记录警告，绝不改变业务执行结果（<see cref="ObserverFailureStrategy.Throw"/> 除外）。
/// 观察者集合为空时开销接近于零。
/// </summary>
public sealed class CqrsDiagnosticsPublisher(
    IServiceProvider services,
    CqrsDiagnosticsOptions? options,
    ILogger<CqrsDiagnosticsPublisher> logger)
{
    public void Publish(CqrsDiagnosticEvent diagnosticEvent)
    {
        foreach (var observer in services.GetServices<ICqrsDiagnosticsObserver>())
        {
            try
            {
                observer.OnEvent(diagnosticEvent);
            }
            catch (Exception ex) when (options?.FailureStrategy != ObserverFailureStrategy.Throw)
            {
                logger.LogWarning(ex, "诊断观察者 {Observer} 回调失败，异常已吞掉（策略=Swallow）",
                    observer.GetType().Name);
            }
        }
    }
}
