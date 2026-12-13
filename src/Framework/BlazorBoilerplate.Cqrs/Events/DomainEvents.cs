namespace BlazorBoilerplate.Cqrs;

/// <summary>
/// 域事件标记：聚合根发生的、过去时命名的业务事实（如 <c>UserCreated</c>）。
/// </summary>
public interface IDomainEvent
{
    /// <summary>事件发生时间（UTC）。</summary>
    DateTimeOffset OccurredOnUtc { get; }
}

/// <summary>域事件处理器：一个事件可被多个处理器订阅（扇出）。</summary>
public interface IDomainEventHandler<in TEvent> : IHandler where TEvent : IDomainEvent
{
    Task HandleAsync(TEvent domainEvent, CancellationToken ct = default);
}

/// <summary>非泛型域事件派发入口，供 Collector 协调流程按运行时类型派发。</summary>
public interface IDomainEventDispatcher
{
    Task DispatchAsync(IDomainEvent domainEvent, CancellationToken ct = default);
}
