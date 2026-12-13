namespace BlazorBoilerplate.Cqrs;

/// <summary>聚合根领域事件非泛型契约，供持久化层在 SaveChangesAsync 后自动统一派发。</summary>
public interface IHasDomainEvents
{
    IReadOnlyList<IDomainEvent> DomainEvents { get; }
    Task DispatchAndClearAsync(IDispatcher dispatcher, CancellationToken ct = default);
    void ClearEvents();
}

/// <summary>V2.0 聚合根标记：只承载领域事件收集，不含业务字段或 ORM 跟踪。</summary>
public interface IAggregateRoot
{
    IReadOnlyCollection<IDomainEvent> DomainEvents { get; }

    void ClearDomainEvents();
}

/// <summary>
/// 聚合根基类：收集领域事件，持久化后由持久化层（或应用层）统一派发。
/// 用法：聚合方法内 <c>Raise(new UserCreated(id))</c>；
/// 持久化提交后自动通过 <see cref="IHasDomainEvents.DispatchAndClearAsync"/> 派发并清空。
/// </summary>
public abstract class AggregateRoot<TId> : IHasDomainEvents, IAggregateRoot
{
    private readonly List<IDomainEvent> _events = [];

    /// <summary>聚合标识。</summary>
    public TId Id { get; protected set; } = default!;

    /// <summary>待派发的领域事件（只读视图）。</summary>
    public IReadOnlyList<IDomainEvent> DomainEvents => _events;

    IReadOnlyCollection<IDomainEvent> IAggregateRoot.DomainEvents => _events;

    /// <summary>记录领域事件。</summary>
    protected void Raise(IDomainEvent domainEvent) => _events.Add(domainEvent);

    /// <summary>派发并清空事件（通常在 SaveChanges 之后调用；先快照清空再派发，避免处理器追加事件时抛集合修改异常）。</summary>
    public async Task DispatchAndClearAsync(IDispatcher dispatcher, CancellationToken ct = default)
    {
        const int maxRounds = 10;
        var round = 0;
        while (_events.Count > 0)
        {
            if (++round > maxRounds)
                throw new InvalidOperationException($"聚合 {GetType().Name} 领域事件级联派发超过最大轮次 {maxRounds}");

            var snapshot = _events.ToArray();
            _events.Clear();
            foreach (var e in snapshot)
                await dispatcher.DispatchAsync(e, ct);
        }
    }

    /// <summary>仅清空事件（不派发，测试/特殊场景用）。</summary>
    public void ClearEvents() => _events.Clear();

    public void ClearDomainEvents() => _events.Clear();
}
