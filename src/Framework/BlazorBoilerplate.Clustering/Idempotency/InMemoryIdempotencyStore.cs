using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions.Distributed;

namespace BlazorBoilerplate.Clustering.Idempotency;

/// <summary>单机降级业务幂等存储（未配置 Redis 时自动启用，支持 TTL 过期）。</summary>
public sealed class InMemoryIdempotencyStore(ILogger<InMemoryIdempotencyStore> logger) : IDistributedIdempotencyStore
{
    private const int CleanupThreshold = 4096;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _entries = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public string Mode => "in-memory";

    public Task<bool> TryBeginAsync(string idempotencyKey, TimeSpan ttl, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        if (ttl <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(ttl), "幂等键过期时间必须大于 0");

        ct.ThrowIfCancellationRequested();

        using var activity = ClusteringDiagnostics.ActivitySource.StartActivity("Idempotency.TryBegin", ActivityKind.Internal);
        activity?.SetTag("idempotency.mode", Mode);
        activity?.SetTag("idempotency.key", idempotencyKey);

        var now = DateTimeOffset.UtcNow;
        bool acquired;
        lock (_gate)
        {
            if (_entries.Count >= CleanupThreshold)
            {
                foreach (var kv in _entries)
                {
                    if (kv.Value <= now)
                        _entries.TryRemove(kv.Key, out _);
                }
            }

            if (_entries.TryGetValue(idempotencyKey, out var expiresAt) && expiresAt > now)
            {
                acquired = false;
            }
            else
            {
                _entries[idempotencyKey] = now + ttl;
                acquired = true;
            }
        }

        activity?.SetTag("idempotency.first_execution", acquired);
        return Task.FromResult(acquired);
    }

    public Task ReleaseAsync(string idempotencyKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            return Task.CompletedTask;

        lock (_gate)
        {
            _entries.TryRemove(idempotencyKey, out _);
        }
        return Task.CompletedTask;
    }

    public async Task<bool> ExecuteOnceAsync(
        string idempotencyKey,
        TimeSpan ttl,
        Func<CancellationToken, Task> action,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (!await TryBeginAsync(idempotencyKey, ttl, ct))
        {
            logger.LogInformation("[Idempotency/Memory] 检测到重复投递，已幂等跳过：{Key}", idempotencyKey);
            return false;
        }

        try
        {
            await action(ct);
            return true;
        }
        catch
        {
            await ReleaseAsync(idempotencyKey, CancellationToken.None);
            throw;
        }
    }
}
