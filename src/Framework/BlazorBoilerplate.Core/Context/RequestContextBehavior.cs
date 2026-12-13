namespace BlazorBoilerplate.Core;

/// <summary>
/// 请求上下文 Behavior：在管线最外层创建/接续 <see cref="RequestContext"/>。
/// <para>
/// AsyncLocal 语义已验证：AsyncLocal 只存放不可变的上下文引用；
/// - 同一请求内嵌套 Dispatcher 调用时，内层 Behavior 读到外层值 → 创建子上下文（继承 RequestId/CorrelationId）；
/// - 子上下文对 Ambient 的赋值随内层异步流结束自然恢复，不会泄漏回父级；
/// - 并发请求运行在不同异步流中，各自持有独立上下文。
/// </para>
/// </summary>
public sealed class RequestContextBehavior<TRequest, TResult>(
    RequestContextOptions? options = null)
    : IPipelineBehavior<TRequest, TResult> where TRequest : IRequest<TResult>
{
    public async Task<TResult> InvokeAsync(TRequest request, PipelineDelegate<TResult> next, CancellationToken ct)
    {
        var parent = RequestContext.Current;
        var context = parent is null
            ? RequestContext.CreateRoot(typeof(TRequest), options?.CorrelationIdProvider?.Invoke())
            : RequestContext.CreateChild(typeof(TRequest), parent);

        var previous = RequestContext.Current;
        RequestContext.SetCurrent(context);
        try
        {
            return await next(ct);
        }
        finally
        {
            // 还原为进入前的值：防御同一异步流中 Behavior 返回后还有代码读取上下文。
            RequestContext.SetCurrent(previous);
        }
    }
}

/// <summary>请求上下文扩展配置。</summary>
public sealed class RequestContextOptions
{
    /// <summary>
    /// 可选的关联标识提供者（例如从 HTTP 头读取 trace-id）。
    /// 返回 null 时使用自动生成的 CorrelationId。
    /// </summary>
    public Func<string?>? CorrelationIdProvider { get; set; }
}
