namespace BlazorBoilerplate.Core;

/// <summary>Collector 协调派发配置：限制事件互相触发造成的无限循环。</summary>
public sealed class DomainEventDispatchOptions
{
    public const int DefaultMaxRounds = 10;

    /// <summary>最大派发轮次；超过即抛异常并由事务协调器回滚。</summary>
    public int MaxRounds { get; set; } = DefaultMaxRounds;
}
