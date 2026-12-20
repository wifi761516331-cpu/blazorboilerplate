using System.Diagnostics;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using BlazorBoilerplate.Abstractions.Distributed;

namespace BlazorBoilerplate.Clustering.Locking;

/// <summary>
/// Redis 分布式锁实现：
/// - 加锁：原子 <c>SET key token PX expiry NX</c>；
/// - 解锁：Lua 脚本原子比对 token 后再 <c>DEL</c>，防止锁过期后误删其他节点的锁；
/// - 支持等待超时轮询（带小抖动）与 OpenTelemetry Span 记录。
/// </summary>
public sealed class RedisDistributedLock(
    IConnectionMultiplexer redis,
    ILogger<RedisDistributedLock> logger) : IDistributedLock
{
    private const string KeyPrefix = "bb:lock:";

    private const string ReleaseLuaScript = """
        if redis.call('get', KEYS[1]) == ARGV[1] then
            return redis.call('del', KEYS[1])
        else
            return 0
        end
        """;

    public string Mode => "redis";

    public async Task<IDistributedLockHandle?> TryAcquireAsync(
        string resourceKey,
        TimeSpan expiry,
        TimeSpan waitTimeout = default,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceKey);
        if (expiry <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(expiry), "锁过期时间必须大于 0");

        using var activity = ClusteringDiagnostics.ActivitySource.StartActivity("DistributedLock.Acquire", ActivityKind.Client);
        activity?.SetTag("lock.mode", Mode);
        activity?.SetTag("lock.resource", resourceKey);
        activity?.SetTag("lock.expiry_ms", expiry.TotalMilliseconds);

        var db = redis.GetDatabase();
        var fullKey = KeyPrefix + resourceKey;
        var token = $"{Environment.MachineName}:{Guid.NewGuid():N}";
        var deadline = waitTimeout > TimeSpan.Zero ? DateTimeOffset.UtcNow + waitTimeout : DateTimeOffset.MinValue;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            if (await db.StringSetAsync(fullKey, token, expiry, When.NotExists))
            {
                activity?.SetTag("lock.acquired", true);
                logger.LogDebug("[DistributedLock/Redis] 获取锁成功：{Resource} (Token={Token}, Expiry={Expiry}ms)",
                    resourceKey, token, expiry.TotalMilliseconds);
                return new RedisLockHandle(db, fullKey, resourceKey, token, logger);
            }

            if (waitTimeout <= TimeSpan.Zero || DateTimeOffset.UtcNow >= deadline)
            {
                activity?.SetTag("lock.acquired", false);
                logger.LogDebug("[DistributedLock/Redis] 获取锁失败（已被占用）：{Resource}", resourceKey);
                return null;
            }

            var remaining = deadline - DateTimeOffset.UtcNow;
            var delayMs = Random.Shared.Next(25, 55);
            var delay = remaining.TotalMilliseconds < delayMs ? remaining : TimeSpan.FromMilliseconds(delayMs);
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, ct);
        }
    }

    private sealed class RedisLockHandle(
        IDatabase db,
        string fullKey,
        string resourceKey,
        string token,
        ILogger logger) : IDistributedLockHandle
    {
        private int _released;

        public string ResourceKey => resourceKey;
        public string LockToken => token;
        public bool IsAcquired => Volatile.Read(ref _released) == 0;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) != 0)
                return;

            try
            {
                var deleted = (long)await db.ScriptEvaluateAsync(
                    ReleaseLuaScript,
                    [(RedisKey)fullKey],
                    [(RedisValue)token]);

                if (deleted == 0)
                {
                    logger.LogWarning("[DistributedLock/Redis] 释放锁时锁已过期或被其他节点接管：{Resource}", resourceKey);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "[DistributedLock/Redis] 释放锁异常（锁将按 TTL 自动过期）：{Resource}", resourceKey);
            }
        }
    }
}
