namespace BlazorBoilerplate.Abstractions.Caching;

/// <summary>集群缓存失效动作类型。</summary>
public enum CacheInvalidationKind
{
    Key = 0,
    Prefix = 1,
    Clear = 2
}

/// <summary>跨节点缓存失效广播消息。</summary>
public sealed record CacheInvalidationMessage(
    CacheInvalidationKind Kind,
    string? Target,
    string SenderInstanceId);

/// <summary>
/// 集群缓存失效广播总线（Backplane）：
/// - 集群模式（已配置 Redis）：通过 Redis Pub/Sub 将任意副本的 Remove / RemoveByPrefix / Clear 实时同步至其余副本，消除多副本本地 L1 缓存脏读；
/// - 单机模式（未配置 Redis）：自动降级为 No-Op 实现，零网络与序列化开销。
/// </summary>
public interface ICacheInvalidationBus
{
    /// <summary>当前是否处于集群广播激活状态。</summary>
    bool IsEnabled { get; }

    /// <summary>当前节点实例唯一标识（用于过滤自身发出的回环消息）。</summary>
    string InstanceId { get; }

    /// <summary>广播单个缓存键失效。</summary>
    void PublishRemove(string key);

    /// <summary>广播按前缀批量失效。</summary>
    void PublishRemoveByPrefix(string prefix);

    /// <summary>广播清空全部缓存。</summary>
    void PublishClear();

    /// <summary>订阅来自其他节点的缓存失效消息。</summary>
    IDisposable Subscribe(Action<CacheInvalidationMessage> onInvalidation);
}
