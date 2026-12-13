namespace BlazorBoilerplate.Core;

/// <summary>
/// Pipeline 组装器：按 DI 注册顺序构建 delegate 链。
/// 规则固定为“先注册 = 最外层”，与具体容器无关。
/// </summary>
public static class PipelineBuilder
{
    public static PipelineDelegate<TResult> Build<TRequest, TResult>(
        TRequest request,
        PipelineDelegate<TResult> terminal,
        IEnumerable<IPipelineBehavior<TRequest, TResult>> behaviors)
        where TRequest : IRequest<TResult>
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(terminal);
        ArgumentNullException.ThrowIfNull(behaviors);

        var chain = terminal;
        // 物化为数组：仅枚举一次，且避免 Reverse() 对非数组源的多次遍历。
        // 注意：这里只复用 Behavior 实例引用（由调用方从当前 Scope 解析），不缓存任何 Scoped 实例。
        var behaviorArray = behaviors as IPipelineBehavior<TRequest, TResult>[] ?? behaviors.ToArray();
        for (var i = behaviorArray.Length - 1; i >= 0; i--)
        {
            var behavior = behaviorArray[i];
            var inner = chain;
            chain = token => behavior.InvokeAsync(request, inner, token);
        }
        return chain;
    }
}
