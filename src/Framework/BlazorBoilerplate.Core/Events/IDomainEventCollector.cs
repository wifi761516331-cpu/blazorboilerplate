namespace BlazorBoilerplate.Core;

/// <summary>
/// 领域事件收集抽象：由使用方从自己的 UnitOfWork / ORM ChangeTracker / 领域对象中提取待派发事件。
/// 核心框架不扫描 EF Core DbContext，也不绑定任何具体 ORM。
/// </summary>
public interface IDomainEventCollector
{
    IReadOnlyCollection<IDomainEvent> Collect();

    /// <summary>仅移除本轮已成功派发的事件，保留事件处理器新产生、等待下一轮的事件。</summary>
    void Remove(IReadOnlyCollection<IDomainEvent> events);

    /// <summary>清空全部待派发事件（重试前重建干净状态时使用）。</summary>
    void Clear();
}
