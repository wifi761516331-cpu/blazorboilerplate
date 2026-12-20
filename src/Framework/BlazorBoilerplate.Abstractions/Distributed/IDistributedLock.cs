namespace BlazorBoilerplate.Abstractions.Distributed;

/// <summary>已获取的分布式锁句柄；释放时按持有者令牌原子解锁，避免误删其他节点的锁。</summary>
public interface IDistributedLockHandle : IAsyncDisposable
{
    /// <summary>被锁定的资源键。</summary>
    string ResourceKey { get; }

    /// <summary>本次加锁唯一持有者令牌。</summary>
    string LockToken { get; }

    /// <summary>是否仍持有锁。</summary>
    bool IsAcquired { get; }
}

/// <summary>
/// 平台分布式锁契约：
/// - 集群模式（已配置 Redis）：基于 Redis SET NX PX + Lua 原子校验释放；
/// - 单机模式（未配置 Redis）：自动降级为进程内内存锁，业务代码零修改。
/// </summary>
public interface IDistributedLock
{
    /// <summary>当前激活的实现模式（"redis" 或 "in-memory"）。</summary>
    string Mode { get; }

    /// <summary>
    /// 尝试获取指定资源的分布式锁。
    /// </summary>
    /// <param name="resourceKey">资源唯一标识（如 "order:create:1001"）。</param>
    /// <param name="expiry">锁自动过期时间（防节点宕机死锁）。</param>
    /// <param name="waitTimeout">等待获取锁的最长时间；为 <see cref="TimeSpan.Zero"/> 时立即返回。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>获取成功返回锁句柄（需 <c>await using</c> 释放）；未获取到返回 <c>null</c>。</returns>
    Task<IDistributedLockHandle?> TryAcquireAsync(
        string resourceKey,
        TimeSpan expiry,
        TimeSpan waitTimeout = default,
        CancellationToken ct = default);
}
