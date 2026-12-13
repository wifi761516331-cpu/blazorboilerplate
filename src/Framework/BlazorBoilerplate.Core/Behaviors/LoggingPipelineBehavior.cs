using Microsoft.Extensions.Logging;

namespace BlazorBoilerplate.Core;

/// <summary>
/// 默认日志行为：记录每条命令/查询的派发与耗时（Debug 级别，异常 Error）。
/// 模块可追加自定义行为（校验/事务/审计），按注册顺序执行。
/// </summary>
public sealed class LoggingPipelineBehavior<TRequest, TResult>(ILogger<Dispatcher> logger)
    : IPipelineBehavior<TRequest, TResult> where TRequest : IRequest<TResult>
{
    public async Task<TResult> InvokeAsync(TRequest request, PipelineDelegate<TResult> next, CancellationToken ct)
    {
        var name = typeof(TRequest).Name;
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            var result = await next(ct);
            logger.LogDebug("{Request} 完成，耗时 {Elapsed:F1}ms", name,
                System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "{Request} 执行失败", name);
            throw;
        }
    }
}
