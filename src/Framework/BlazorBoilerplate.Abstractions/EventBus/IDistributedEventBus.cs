namespace BlazorBoilerplate.Abstractions.EventBus;

/// <summary>平台标准分布式事件主题名常量。</summary>
public static class DistributedEventTopics
{
    /// <summary>文件管理模块完成文件上传后的分布式集成事件。</summary>
    public const string FileUploaded = "files.uploaded";
}

/// <summary>文件上传完成的跨模块集成事件载荷（JSON 可序列化，与存储实现解耦）。</summary>
public sealed record FileUploadedIntegrationEvent(
    Guid FileId,
    string FileName,
    string ContentType,
    string StorageKey,
    string Scene,
    string Url,
    string SourcePod,
    DateTimeOffset UploadedAtUtc);

/// <summary>
/// 分布式事件总线发布契约：
/// - 集群模式（PostgreSQL + Redis）：经 CAP Outbox（PostgreSQL 事务表）+ Redis Streams 可靠投递；
/// - 单机模式（SQLite / 未配 Redis）：自动退化为进程内直连派发，模块代码零修改。
/// </summary>
public interface IDistributedEventBus
{
    /// <summary>当前激活的传输模式名称（如 "cap-redis-postgresql" / "in-memory"）。</summary>
    string Mode { get; }

    /// <summary>发布分布式集成事件到指定主题。</summary>
    Task PublishAsync<T>(string topic, T payload, CancellationToken ct = default) where T : class;
}

/// <summary>
/// 分布式事件订阅路由器（宿主单例，经 ModuleRuntime 桥接给各动态模块）：
/// 模块无需直接引用 CAP / RabbitMQ / Redis，只需面向本契约按主题注册处理委托即可。
/// </summary>
public interface IDistributedEventRouter
{
    /// <summary>注册主题订阅处理器（moduleId 用于模块卸载时自动摘除）。</summary>
    void Subscribe<T>(string topic, string moduleId, Func<T, CancellationToken, Task> handler) where T : class;

    /// <summary>卸载某模块注册的全部订阅。</summary>
    void UnsubscribeModule(string moduleId);

    /// <summary>由底层传输层（CAP 或 InMemory）调用：将主题消息路由到对应订阅处理器。</summary>
    Task DispatchAsync(string topic, string payloadJson, CancellationToken ct = default);
}
