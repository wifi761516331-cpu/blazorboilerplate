using System.Collections.Concurrent;
using System.Diagnostics;
using BlazorBoilerplate.Abstractions.Distributed;

namespace BlazorBoilerplate.Clustering.Locking;

/// <summary>单机降级分布式锁实现（未配置 Redis 时自动启用，支持过期与持有者校验）。</summary>
public sealed class InMemoryDistributedLock : IDistributedLock
{
    private sealed record LockEntry(string Token, DateTimeOffset ExpiresAtUtc);

    private const int CleanupThreshold = 4096;
    private readonly ConcurrentDictionary<string, LockEntry> _locks = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public string Mode => "in-memory";

    public async Task<IDistributedLockHandle?> TryAcquireAsync(
        string resourceKey,
        TimeSpan expiry,
        TimeSpan waitTimeout = default,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceKey);
        if (expiry <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(expiry), "锁过期时间必须大于 0");

        using var activity = ClusteringDiagnostics.ActivitySource.StartActivity("DistributedLock.Acquire", ActivityKind.Internal);
        activity?.SetTag("lock.mode", Mode);
        activity?.SetTag("lock.resource", resourceKey);

        var token = $"{Environment.MachineName}:{Guid.NewGuid():N}";
        var deadline = waitTimeout > TimeSpan.Zero ? DateTimeOffset.UtcNow + waitTimeout : DateTimeOffset.MinValue;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            var now = DateTimeOffset.UtcNow;
            var acquired = false;
            lock (_gate)
            {
                if (_locks.Count >= CleanupThreshold)
                {
                    foreach (var kv in _locks)
                    {
                        if (kv.Value.ExpiresAtUtc <= now)
                            _locks.TryRemove(kv.Key, out _);
                    }
                }

                if (!_locks.TryGetValue(resourceKey, out var existing) || existing.ExpiresAtUtc <= now)
                {
                    _locks[resourceKey] = new LockEntry(token, now + expiry);
                    acquired = true;
                }
            }

            if (acquired)
            {
                activity?.SetTag("lock.acquired", true);
                return new MemoryLockHandle(this, resourceKey, token);
            }

            if (waitTimeout <= TimeSpan.Zero || DateTimeOffset.UtcNow >= deadline)
            {
                activity?.SetTag("lock.acquired", false);
                return null;
            }

            var remaining = deadline - DateTimeOffset.UtcNow;
            var delay = remaining.TotalMilliseconds < 25 ? remaining : TimeSpan.FromMilliseconds(25);
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, ct);
        }
    }

    private void Release(string resourceKey, string token)
    {
        lock (_gate)
        {
            if (_locks.TryGetValue(resourceKey, out var existing) && existing.Token == token)
                _locks.TryRemove(resourceKey, out _);
        }
    }

    private sealed class MemoryLockHandle(InMemoryDistributedLock owner, string resourceKey, string token) : IDistributedLockHandle
    {
        private int _released;

        public string ResourceKey => resourceKey;
        public string LockToken => token;
        public bool IsAcquired => Volatile.Read(ref _released) == 0;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
                owner.Release(resourceKey, token);
            return ValueTask.CompletedTask;
        }
    }
}
