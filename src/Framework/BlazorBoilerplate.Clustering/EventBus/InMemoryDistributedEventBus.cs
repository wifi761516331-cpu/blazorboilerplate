using System.Text.Json;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions.EventBus;

namespace BlazorBoilerplate.Clustering.EventBus;

/// <summary>单机/降级模式（SQLite 或未配置 Redis）下的内存事件总线：直接同步路由到进程内订阅方。</summary>
public sealed class InMemoryDistributedEventBus(
    IDistributedEventRouter router,
    ILogger<InMemoryDistributedEventBus> logger) : IDistributedEventBus
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string Mode => "in-memory";

    public async Task PublishAsync<T>(string topic, T payload, CancellationToken ct = default) where T : class
    {
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        logger.LogDebug("[EventBus/InMemory] 进程内派发事件 {Topic}", topic);
        await router.DispatchAsync(topic, json, ct);
    }
}
