namespace BlazorBoilerplate.Abstractions.Distributed;

/// <summary>
/// 消费端业务幂等存储契约：
/// 用于应对 CAP / 消息队列“至少投递一次”语义下的重复投递，保证关键业务（扣款、建单、状态变更等）
/// 在同一幂等键下只成功执行一次。
/// - 集群模式（已配置 Redis）：基于 Redis SET NX EX 跨节点原子去重；
/// - 单机模式（未配置 Redis）：自动降级为进程内 TTL 去重表。
/// </summary>
public interface IDistributedIdempotencyStore
{
    /// <summary>当前激活的实现模式（"redis" 或 "in-memory"）。</summary>
    string Mode { get; }

    /// <summary>
    /// 原子尝试占位：仅当 <paramref name="idempotencyKey"/> 尚未存在时写入并设置过期时间。
    /// 返回 <c>true</c> 表示首次执行允许继续；返回 <c>false</c> 表示已处理或正在处理，应跳过。
    /// </summary>
    Task<bool> TryBeginAsync(string idempotencyKey, TimeSpan ttl, CancellationToken ct = default);

    /// <summary>执行失败时释放占位，允许上游（如 CAP 重试机制）稍后重新消费。</summary>
    Task ReleaseAsync(string idempotencyKey, CancellationToken ct = default);

    /// <summary>
    /// 原子幂等执行包装器：首次调用执行 <paramref name="action"/> 并保留去重记录；
    /// 重复调用直接跳过并返回 <c>false</c>；若业务抛出异常则自动释放占位并向上抛出以便重试。
    /// </summary>
    Task<bool> ExecuteOnceAsync(
        string idempotencyKey,
        TimeSpan ttl,
        Func<CancellationToken, Task> action,
        CancellationToken ct = default);
}
