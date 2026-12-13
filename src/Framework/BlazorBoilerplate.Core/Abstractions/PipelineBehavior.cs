namespace BlazorBoilerplate.Core;

/// <summary>
/// 管线行为：包裹在 Handler 执行外圈的横切逻辑（日志、事务、校验…）。
/// 按 DI 注册顺序执行：先注册的 Behavior 位于最外圈。
/// </summary>
public interface IPipelineBehavior<in TRequest, TResult> where TRequest : IRequest<TResult>
{
    Task<TResult> InvokeAsync(TRequest request, PipelineDelegate<TResult> next, CancellationToken ct);
}

/// <summary>管线中的下一环：调用即执行后续行为 + 最终 Handler。</summary>
public delegate Task<TResult> PipelineDelegate<TResult>(CancellationToken ct);
