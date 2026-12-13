namespace BlazorBoilerplate.Core;

/// <summary>
/// 不依赖任何 ORM 的默认收集器：由应用代码显式登记聚合根产生的事件。
/// </summary>
public sealed class DomainEventCollector : IDomainEventCollector
{
    private readonly List<IDomainEvent> _events = [];
    private readonly object _gate = new();

    public void Add(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        lock (_gate)
            _events.Add(domainEvent);
    }

    public void AddRange(IEnumerable<IDomainEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        lock (_gate)
            _events.AddRange(events);
    }

    public IReadOnlyCollection<IDomainEvent> Collect()
    {
        lock (_gate)
            return _events.ToArray();
    }

    public void Remove(IReadOnlyCollection<IDomainEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        lock (_gate)
        {
            foreach (var domainEvent in events)
                _events.Remove(domainEvent);
        }
    }

    public void Clear()
    {
        lock (_gate)
            _events.Clear();
    }
}
