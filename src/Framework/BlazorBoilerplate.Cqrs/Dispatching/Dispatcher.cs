using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BlazorBoilerplate.Cqrs;

/// <summary>
/// 默认调度器实现：
/// - Command / Query：从当前 Scope 解析唯一 Handler，按注册顺序穿过 Pipeline（先注册 = 最外圈）；
/// - Domain Event / Notification：进程内同步、顺序扇出，Fail-Fast（首个失败即停止并向上传播）。
/// <para>Dispatcher 只负责调度：不创建 Scope、不含业务逻辑。</para>
/// </summary>
public sealed class Dispatcher(IServiceProvider services, ILogger<Dispatcher> logger, CqrsDiagnosticsPublisher? diagnostics = null)
    : IDispatcher, IDomainEventDispatcher
{
    /// <summary>
    /// 域事件派发元数据缓存：只缓存（Handler 接口类型 + Handle 方法）这类不可变类型信息，
    /// 绝不缓存 Scoped Handler 或事务对象实例。并发调用安全。
    /// </summary>
    private static readonly ConcurrentDictionary<Type, (Type HandlerInterface, MethodInfo HandleMethod)> EventMetadata = new();

    public async Task SendAsync<TCommand>(TCommand command, CancellationToken ct = default)
        where TCommand : ICommand
    {
        ArgumentNullException.ThrowIfNull(command);

        var handlerType = typeof(ICommandHandler<TCommand>);
        if (services.GetService(handlerType) is not ICommandHandler<TCommand> handler)
            throw new HandlerNotFoundException(typeof(TCommand), handlerType);

        // 无返回值命令用显式 Unit 结果，与有返回值命令共用同一套 Pipeline。
        PipelineDelegate<Unit> chain = async token =>
        {
            PublishHandlerStarted(typeof(TCommand), handler.GetType());
            await handler.HandleAsync(command, token);
            return Unit.Value;
        };
        chain = PipelineBuilder.Build(command, chain, services.GetServices<IPipelineBehavior<TCommand, Unit>>());
        await chain(ct);
    }

    public Task<TResult> SendAsync<TCommand, TResult>(TCommand command, CancellationToken ct = default)
        where TCommand : ICommand<TResult>
    {
        ArgumentNullException.ThrowIfNull(command);

        var handlerType = typeof(ICommandHandler<TCommand, TResult>);
        if (services.GetService(handlerType) is not ICommandHandler<TCommand, TResult> handler)
            throw new HandlerNotFoundException(typeof(TCommand), handlerType);

        PublishHandlerStarted(typeof(TCommand), handler.GetType());

        PipelineDelegate<TResult> chain = token =>
        {
            PublishHandlerStarted(typeof(TCommand), handler.GetType());
            return handler.HandleAsync(command, token);
        };
        chain = PipelineBuilder.Build(command, chain, services.GetServices<IPipelineBehavior<TCommand, TResult>>());
        return chain(ct);
    }

    public Task<TResult> QueryAsync<TQuery, TResult>(TQuery query, CancellationToken ct = default)
        where TQuery : IQuery<TResult>
    {
        ArgumentNullException.ThrowIfNull(query);

        var handlerType = typeof(IQueryHandler<TQuery, TResult>);
        if (services.GetService(handlerType) is not IQueryHandler<TQuery, TResult> handler)
            throw new HandlerNotFoundException(typeof(TQuery), handlerType);

        PipelineDelegate<TResult> chain = token =>
        {
            PublishHandlerStarted(typeof(TQuery), handler.GetType());
            return handler.HandleAsync(query, token);
        };
        chain = PipelineBuilder.Build(query, chain, services.GetServices<IPipelineBehavior<TQuery, TResult>>());
        return chain(ct);
    }

    public Task DispatchAsync<TEvent>(TEvent domainEvent, CancellationToken ct = default)
        where TEvent : IDomainEvent
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        return DispatchRuntimeAsync(domainEvent, ct);
    }

    Task IDomainEventDispatcher.DispatchAsync(IDomainEvent domainEvent, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        return DispatchRuntimeAsync(domainEvent, ct);
    }

    public async Task PublishAsync<TNotification>(TNotification notification, CancellationToken ct = default)
        where TNotification : INotification
    {
        ArgumentNullException.ThrowIfNull(notification);

        foreach (var handler in services.GetServices<INotificationHandler<TNotification>>())
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await handler.HandleAsync(notification, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "通知 {Notification} 的处理器 {Handler} 执行失败，停止后续派发",
                    typeof(TNotification).Name, handler!.GetType().Name);
                throw;
            }
        }
    }

    /// <summary>发布 HandlerStarted 诊断事件（观察者为空时零开销）。</summary>
    private void PublishHandlerStarted(Type requestType, Type handlerType)
    {
        if (diagnostics is null)
            return;
        diagnostics.Publish(new CqrsDiagnosticEvent
        {
            Phase = CqrsDiagnosticPhase.HandlerStarted,
            RequestTypeName = requestType.FullName ?? requestType.Name,
            HandlerTypeName = handlerType.FullName ?? handlerType.Name,
            RequestId = RequestContext.Current?.RequestId,
            CorrelationId = RequestContext.Current?.CorrelationId,
            Depth = RequestContext.Current?.Depth ?? 0
        });
    }

    /// <summary>
    /// Collector 派发用非泛型入口：按事件运行时类型解析 IDomainEventHandler&lt;T&gt;，
    /// 保留 Fail-Fast 与原始异常栈。
    /// </summary>
    private async Task DispatchRuntimeAsync(IDomainEvent domainEvent, CancellationToken ct)
    {
        var eventType = domainEvent.GetType();
        var (handlerType, method) = EventMetadata.GetOrAdd(eventType, static t =>
        {
            var ht = typeof(IDomainEventHandler<>).MakeGenericType(t);
            return (ht, ht.GetMethod(nameof(IDomainEventHandler<IDomainEvent>.HandleAsync))!);
        });

        foreach (var handler in services.GetServices(handlerType))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var invocation = method.Invoke(handler, [domainEvent, ct]);
                if (invocation is Task task)
                    await task;
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                logger.LogError(ex.InnerException, "域事件 {Event} 的处理器 {Handler} 执行失败，停止后续派发",
                    eventType.Name, handler!.GetType().Name);
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "域事件 {Event} 的处理器 {Handler} 执行失败，停止后续派发",
                    eventType.Name, handler!.GetType().Name);
                throw;
            }
        }
    }
}
