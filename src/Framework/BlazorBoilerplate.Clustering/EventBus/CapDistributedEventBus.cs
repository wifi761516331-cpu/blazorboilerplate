using System.Text.Json;
using DotNetCore.CAP;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions.EventBus;

namespace BlazorBoilerplate.Clustering.EventBus;

/// <summary>
/// 基于 CAP（PostgreSQL Outbox + Redis Streams）的分布式事件发布器。
/// 宿主单例，每次发布按需创建 Scope 解析 <see cref="ICapPublisher"/>，安全支持动态模块桥接与后台任务调用。
/// </summary>
public sealed class CapDistributedEventBus(
    IServiceScopeFactory scopeFactory,
    ILogger<CapDistributedEventBus> logger) : IDistributedEventBus
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string Mode => "cap-redis-postgresql";

    public async Task PublishAsync<T>(string topic, T payload, CancellationToken ct = default) where T : class
    {
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        using var scope = scopeFactory.CreateScope();
        var capPublisher = scope.ServiceProvider.GetRequiredService<ICapPublisher>();
        await capPublisher.PublishAsync(topic, json, cancellationToken: ct);
        logger.LogInformation("[EventBus/CAP] 已发布分布式事件 {Topic}（来源 Pod={Pod}）", topic, Environment.MachineName);
    }
}
