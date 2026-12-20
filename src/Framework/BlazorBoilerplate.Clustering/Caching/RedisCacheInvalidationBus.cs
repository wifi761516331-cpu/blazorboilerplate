using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using BlazorBoilerplate.Abstractions.Caching;

namespace BlazorBoilerplate.Clustering.Caching;

/// <summary>
/// 基于 Redis Pub/Sub 的集群缓存失效总线：
/// - 写/失效路径采用非阻塞 Fire-and-Forget 发布，绝不拖慢业务请求，且 Redis 短暂抖动时不抛业务异常；
/// - 订阅路径自动过滤本实例自身发出的消息，防止回环广播风暴。
/// </summary>
public sealed class RedisCacheInvalidationBus : ICacheInvalidationBus, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<RedisCacheInvalidationBus> _logger;
    private readonly RedisChannel _channel;
    private readonly ConcurrentDictionary<Guid, Action<CacheInvalidationMessage>> _handlers = new();
    private readonly object _subscribeGate = new();
    private bool _subscribed;
    private bool _disposed;

    public RedisCacheInvalidationBus(
        IConnectionMultiplexer redis,
        IOptions<RedisOptions> options,
        ILogger<RedisCacheInvalidationBus> logger)
    {
        _redis = redis;
        _logger = logger;
        var channelName = string.IsNullOrWhiteSpace(options.Value.CacheInvalidationChannel)
            ? "bb:cluster:cache:invalidation"
            : options.Value.CacheInvalidationChannel.Trim();
        _channel = RedisChannel.Literal(channelName);
        InstanceId = $"{Environment.MachineName}:{Environment.ProcessId}:{Guid.NewGuid():N}";
    }

    public bool IsEnabled => true;

    public string InstanceId { get; }

    public void PublishRemove(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return;
        Publish(new CacheInvalidationMessage(CacheInvalidationKind.Key, key, InstanceId));
    }

    public void PublishRemoveByPrefix(string prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix))
            return;
        Publish(new CacheInvalidationMessage(CacheInvalidationKind.Prefix, prefix, InstanceId));
    }

    public void PublishClear() =>
        Publish(new CacheInvalidationMessage(CacheInvalidationKind.Clear, null, InstanceId));

    public IDisposable Subscribe(Action<CacheInvalidationMessage> onInvalidation)
    {
        ArgumentNullException.ThrowIfNull(onInvalidation);

        var id = Guid.NewGuid();
        _handlers[id] = onInvalidation;
        EnsureRedisSubscribed();
        return new Subscription(this, id);
    }

    private void Publish(CacheInvalidationMessage message)
    {
        if (_disposed)
            return;

        try
        {
            var payload = JsonSerializer.Serialize(message, JsonOptions);
            _redis.GetSubscriber().Publish(_channel, payload, CommandFlags.FireAndForget);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "集群缓存失效广播发布失败（Kind={Kind}, Target={Target}）", message.Kind, message.Target);
        }
    }

    private void EnsureRedisSubscribed()
    {
        if (_subscribed || _disposed)
            return;

        lock (_subscribeGate)
        {
            if (_subscribed || _disposed)
                return;

            try
            {
                _redis.GetSubscriber().Subscribe(_channel, OnRedisMessage);
                _subscribed = true;
                _logger.LogInformation("集群缓存失效总线已订阅 Redis 频道 {Channel}（InstanceId={InstanceId}）", _channel, InstanceId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "订阅集群缓存失效 Redis 频道 {Channel} 失败", _channel);
            }
        }
    }

    private void OnRedisMessage(RedisChannel _, RedisValue value)
    {
        if (value.IsNullOrEmpty || _disposed)
            return;

        CacheInvalidationMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<CacheInvalidationMessage>(value.ToString(), JsonOptions);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "忽略无法解析的集群缓存失效消息");
            return;
        }

        if (message is null || string.Equals(message.SenderInstanceId, InstanceId, StringComparison.Ordinal))
            return;

        foreach (var handler in _handlers.Values)
        {
            try
            {
                handler(message);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "处理集群缓存失效消息失败（Kind={Kind}, Target={Target}）", message.Kind, message.Target);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _handlers.Clear();

        if (_subscribed)
        {
            try
            {
                _redis.GetSubscriber().Unsubscribe(_channel, OnRedisMessage);
            }
            catch
            {
                // 宿主停机清理时忽略连接已断异常
            }
        }
    }

    private sealed class Subscription(RedisCacheInvalidationBus owner, Guid id) : IDisposable
    {
        public void Dispose() => owner._handlers.TryRemove(id, out _);
    }
}
