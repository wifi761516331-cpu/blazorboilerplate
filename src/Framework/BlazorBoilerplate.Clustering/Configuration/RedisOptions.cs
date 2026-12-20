namespace BlazorBoilerplate.Clustering;

/// <summary>集群共享基础设施配置（配置节 Redis）。</summary>
public sealed class RedisOptions
{
    public const string SectionName = "Redis";

    /// <summary>Redis 连接串（留空则退化为单机模式，不连接 Redis）。</summary>
    public string ConnectionString { get; set; } = "";

    /// <summary>多副本共享的 DataProtection 应用标识，所有宿主必须一致。</summary>
    public string ApplicationName { get; set; } = "blazorboilerplate";

    /// <summary>DataProtection 密钥在 Redis 中的 Key 名称。</summary>
    public string DataProtectionKeysKey { get; set; } = "bb-dataprotection-keys";

    /// <summary>SignalR Backplane 在 Redis 中的频道前缀。</summary>
    public string SignalRChannelPrefix { get; set; } = "bb-signalr";

    /// <summary>集群缓存失效广播在 Redis Pub/Sub 中的频道名称。</summary>
    public string CacheInvalidationChannel { get; set; } = "bb:cluster:cache:invalidation";

    public bool IsEnabled => !string.IsNullOrWhiteSpace(ConnectionString);
}
