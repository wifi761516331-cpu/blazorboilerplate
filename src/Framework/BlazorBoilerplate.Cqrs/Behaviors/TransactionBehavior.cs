using Microsoft.Extensions.Logging;

namespace BlazorBoilerplate.Cqrs;

/// <summary>
/// 命令事务边界：仅对 Command 生效，Query 直通。
/// <para>成功路径：Begin → Handler → Collector 收集并同步派发 Domain Event（多轮）→ Commit。</para>
/// <para>失败路径：Begin → Handler/事件失败 → 用 <see cref="CancellationToken.None"/> 回滚 → 保留原始异常向上抛出。</para>
/// <para>当容器未注册 <see cref="ITransactionManager"/> 时自动降级为直通；未注册 Collector 时兼容旧的 Handler 内显式 DispatchAsync 模式。</para>
/// </summary>
public sealed class TransactionBehavior<TRequest, TResult>(
    ILogger<TransactionBehavior<TRequest, TResult>> logger,
    ITransactionManager? transactionManager = null,
    IDomainEventCollector? collector = null,
    IDomainEventDispatcher? eventDispatcher = null,
    DomainEventDispatchOptions? dispatchOptions = null,
    CqrsDiagnosticsPublisher? diagnostics = null)
    : IPipelineBehavior<TRequest, TResult> where TRequest : IRequest<TResult>
{
    public async Task<TResult> InvokeAsync(
        TRequest request,
        PipelineDelegate<TResult> next,
        CancellationToken ct)
    {
        // Query、显式声明免事务的编排命令、以及未启用事务的宿主直接透传，不产生任何事务开销。
        if (transactionManager is null || !IsCommand() || request is INonTransactionalCommand)
            return await next(ct);

        // 外层事务已存在时由外层负责提交/回滚（避免嵌套事务与重复提交）。
        if (transactionManager.IsActive)
        {
            logger.LogDebug("{Request} 已处于活动事务中，沿用外层事务边界", typeof(TRequest).Name);
            return await next(ct);
        }

        return await transactionManager.ExecuteInStrategyAsync(async innerCt =>
        {
            await transactionManager.BeginAsync(innerCt);
            try
            {
                var result = await next(innerCt);

                // V2.0：事务提交前统一收集并派发聚合事件（未注册 Collector 时保持旧行为）。
                if (collector is not null && eventDispatcher is not null)
                    await DispatchCollectedEventsAsync(innerCt);

                diagnostics?.Publish(new CqrsDiagnosticEvent
                {
                    Phase = CqrsDiagnosticPhase.TransactionCommitting,
                    RequestTypeName = typeof(TRequest).FullName ?? typeof(TRequest).Name,
                    RequestId = RequestContext.Current?.RequestId
                });
                await transactionManager.CommitAsync(innerCt);
                return result;
            }
            catch (Exception ex)
            {
                try
                {
                    // 原 Token 可能已取消，清理必须使用不受取消影响的 Token。
                    await transactionManager.RollbackAsync(CancellationToken.None);
                }
                catch (Exception rollbackEx)
                {
                    logger.LogError(rollbackEx, "{Request} 事务回滚失败；原始异常：{Message}",
                        typeof(TRequest).Name, ex.Message);
                    // 两个异常都保留，绝不覆盖业务异常。
                    throw new AggregateException(
                        $"{typeof(TRequest).Name} 执行失败且事务回滚失败", ex, rollbackEx);
                }

                throw;
            }
        }, ct);
    }

    private async Task DispatchCollectedEventsAsync(CancellationToken ct)
    {
        var maxRounds = Math.Max(1, dispatchOptions?.MaxRounds ?? DomainEventDispatchOptions.DefaultMaxRounds);

        for (var round = 1; round <= maxRounds; round++)
        {
            var events = collector!.Collect();
            if (events.Count == 0)
                return;

            logger.LogDebug("{Request} 第 {Round} 轮派发 {Count} 个领域事件",
                typeof(TRequest).Name, round, events.Count);
            diagnostics?.Publish(new CqrsDiagnosticEvent
            {
                Phase = CqrsDiagnosticPhase.DomainEventDispatchStarted,
                RequestTypeName = typeof(TRequest).FullName ?? typeof(TRequest).Name,
                RequestId = RequestContext.Current?.RequestId,
                EventCount = events.Count,
                EventRound = round
            });

            foreach (var domainEvent in events)
                await eventDispatcher!.DispatchAsync(domainEvent, ct);

            // 仅移除本轮事件；事件处理器内新产生的事件留到下一轮收集。
            collector.Remove(events);
        }

        if (collector!.Collect().Count > 0)
            throw new InvalidOperationException(
                $"领域事件派发超过最大轮次 {maxRounds}，已回滚以避免无限循环");
    }

    /// <summary>识别 Command（含无返回值 ICommand 与 ICommand&lt;T&gt;），排除 Query。</summary>
    private static bool IsCommand() => CqrsRequestKind.IsCommand(typeof(TRequest));
}
