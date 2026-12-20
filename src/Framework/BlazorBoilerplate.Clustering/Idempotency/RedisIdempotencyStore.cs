using System.Diagnostics;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using BlazorBoilerplate.Abstractions.Distributed;

namespace BlazorBoilerplate.Clustering.Idempotency;

/// <summary>
/// Redis 消费端业务幂等存储实现：
/// 基于 <c>SET bb:idem:{key} {pod} EX {ttl} NX</c> 实现跨 Pod 原子去重；
/// 若业务回调抛异常，自动删除占位键，允许 CAP 后续重试。
/// </summary>
public sealed class RedisIdempotencyStore(
    IConnectionMultiplexer redis,
    ILogger<RedisIdempotencyStore> logger) : IDistributedIdempotencyStore
{
    private const string KeyPrefix = "bb:idem:";

    public string Mode => "redis";

    public async Task<bool> TryBeginAsync(string idempotencyKey, TimeSpan ttl, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        if (ttl <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(ttl), "幂等键过期时间必须大于 0");

        ct.ThrowIfCancellationRequested();

        using var activity = ClusteringDiagnostics.ActivitySource.StartActivity("Idempotency.TryBegin", ActivityKind.Client);
        activity?.SetTag("idempotency.mode", Mode);
        activity?.SetTag("idempotency.key", idempotencyKey);

        var db = redis.GetDatabase();
        var acquired = await db.StringSetAsync(KeyPrefix + idempotencyKey, Environment.MachineName, ttl, When.NotExists);
        activity?.SetTag("idempotency.first_execution", acquired);
        return acquired;
    }

    public async Task ReleaseAsync(string idempotencyKey, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey)) return;
        ct.ThrowIfCancellationRequested();

        var db = redis.GetDatabase();
        await db.KeyDeleteAsync(KeyPrefix + idempotencyKey);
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
            logger.LogInformation("[Idempotency/Redis] 检测到重复投递，已幂等跳过：{Key}", idempotencyKey);
            return false;
        }

        try
        {
            await action(ct);
            return true;
        }
        catch
        {
            try
            {
                await ReleaseAsync(idempotencyKey, CancellationToken.None);
            }
            catch (Exception releaseEx)
            {
                logger.LogWarning(releaseEx, "[Idempotency/Redis] 业务失败后释放幂等占位失败：{Key}", idempotencyKey);
            }
            throw;
        }
    }
}
