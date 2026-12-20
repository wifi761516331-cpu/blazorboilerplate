using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions.EventBus;

namespace BlazorBoilerplate.Clustering.EventBus;

/// <summary>
/// 进程级分布式事件路由器：
/// 负责维护各动态模块注册的订阅委托，将底层传输（CAP / InMemory）送达的 JSON 载荷反序列化后派发给订阅方。
/// </summary>
public sealed class DistributedEventRouter(ILogger<DistributedEventRouter> logger) : IDistributedEventRouter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private sealed record SubscriptionEntry(string ModuleId, Func<string, CancellationToken, Task> Invoker);

    private readonly ConcurrentDictionary<string, List<SubscriptionEntry>> _topics = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();

    public void Subscribe<T>(string topic, string moduleId, Func<T, CancellationToken, Task> handler) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(topic);
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentNullException.ThrowIfNull(handler);

        var entry = new SubscriptionEntry(moduleId, async (json, ct) =>
        {
            var payload = JsonSerializer.Deserialize<T>(json, JsonOptions);
            if (payload is null)
            {
                logger.LogWarning("[EventBus] 主题 {Topic} 反序列化为 {Type} 返回空，跳过模块 {ModuleId}",
                    topic, typeof(T).Name, moduleId);
                return;
            }
            await handler(payload, ct);
        });

        lock (_gate)
        {
            var list = _topics.GetOrAdd(topic, _ => []);
            list.Add(entry);
        }

        logger.LogInformation("[EventBus] 模块 {ModuleId} 已订阅主题 {Topic}", moduleId, topic);
    }

    public void UnsubscribeModule(string moduleId)
    {
        if (string.IsNullOrWhiteSpace(moduleId)) return;
        lock (_gate)
        {
            foreach (var list in _topics.Values)
                list.RemoveAll(e => e.ModuleId.Equals(moduleId, StringComparison.OrdinalIgnoreCase));
        }
    }

    public async Task DispatchAsync(string topic, string payloadJson, CancellationToken ct = default)
    {
        SubscriptionEntry[] snapshot;
        lock (_gate)
        {
            if (!_topics.TryGetValue(topic, out var list) || list.Count == 0)
                return;
            snapshot = [.. list];
        }

        foreach (var sub in snapshot)
        {
            await sub.Invoker(payloadJson, ct);
        }
    }
}
