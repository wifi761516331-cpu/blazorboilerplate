namespace BlazorBoilerplate.Cqrs;

/// <summary>
/// 诊断 Behavior：设计上处于管线最外层（在 AddSmartCqrs(options) 中最先注册），
/// 发布 RequestStarted / RequestCompleted / RequestFailed。
/// 回调异常由 <see cref="CqrsDiagnosticsPublisher"/> 按策略处理，不影响业务结果。
/// </summary>
public sealed class DiagnosticsBehavior<TRequest, TResult>(CqrsDiagnosticsPublisher? publisher = null)
    : IPipelineBehavior<TRequest, TResult> where TRequest : IRequest<TResult>
{
    public async Task<TResult> InvokeAsync(TRequest request, PipelineDelegate<TResult> next, CancellationToken ct)
    {
        if (publisher is null)
            return await next(ct);

        var context = RequestContext.Current;
        publisher.Publish(new CqrsDiagnosticEvent
        {
            Phase = CqrsDiagnosticPhase.RequestStarted,
            RequestTypeName = typeof(TRequest).FullName ?? typeof(TRequest).Name,
            RequestId = context?.RequestId,
            CorrelationId = context?.CorrelationId,
            Depth = context?.Depth ?? 0,
            BehaviorTypeName = nameof(DiagnosticsBehavior<TRequest, TResult>)
        });

        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            var result = await next(ct);
            publisher.Publish(new CqrsDiagnosticEvent
            {
                Phase = CqrsDiagnosticPhase.RequestCompleted,
                RequestTypeName = typeof(TRequest).FullName ?? typeof(TRequest).Name,
                RequestId = context?.RequestId,
                CorrelationId = context?.CorrelationId,
                Depth = context?.Depth ?? 0,
                Attempt = context?.Tags.TryGetValue("cqrs.attempt", out var attempt) == true ? attempt as int? : null,
                Elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start)
            });
            return result;
        }
        catch (Exception ex)
        {
            publisher.Publish(new CqrsDiagnosticEvent
            {
                Phase = CqrsDiagnosticPhase.RequestFailed,
                RequestTypeName = typeof(TRequest).FullName ?? typeof(TRequest).Name,
                RequestId = context?.RequestId,
                CorrelationId = context?.CorrelationId,
                Depth = context?.Depth ?? 0,
                Attempt = context?.Tags.TryGetValue("cqrs.attempt", out var attempt) == true ? attempt as int? : null,
                Elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start),
                ExceptionTypeName = ex.GetType().FullName
            });
            throw;
        }
    }
}
