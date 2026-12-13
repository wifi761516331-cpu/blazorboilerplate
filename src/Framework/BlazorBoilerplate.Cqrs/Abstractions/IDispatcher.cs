namespace BlazorBoilerplate.Cqrs;

/// <summary>CQRS 调度器：控制器/页面只依赖本接口，不直接依赖具体 Handler。</summary>
public interface IDispatcher
{
    /// <summary>派发无返回值命令（走完整管线）。</summary>
    Task SendAsync<TCommand>(TCommand command, CancellationToken ct = default)
        where TCommand : ICommand;

    /// <summary>派发有返回值命令（走完整管线）。</summary>
    Task<TResult> SendAsync<TCommand, TResult>(TCommand command, CancellationToken ct = default)
        where TCommand : ICommand<TResult>;

    /// <summary>执行查询（走完整管线）。</summary>
    Task<TResult> QueryAsync<TQuery, TResult>(TQuery query, CancellationToken ct = default)
        where TQuery : IQuery<TResult>;

    /// <summary>派发域事件：同步扇出到所有订阅该事件类型的处理器。</summary>
    Task DispatchAsync<TEvent>(TEvent domainEvent, CancellationToken ct = default)
        where TEvent : IDomainEvent;

    /// <summary>发布通知：同步顺序扇出到所有处理器，Fail-Fast。</summary>
    Task PublishAsync<TNotification>(TNotification notification, CancellationToken ct = default)
        where TNotification : INotification;
}
