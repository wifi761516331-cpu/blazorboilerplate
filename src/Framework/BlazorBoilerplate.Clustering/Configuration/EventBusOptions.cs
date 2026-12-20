namespace BlazorBoilerplate.Clustering;

/// <summary>分布式事件总线配置（配置节 EventBus）。</summary>
public sealed class EventBusOptions
{
    public const string SectionName = "EventBus";

    /// <summary>是否启用 CAP 分布式事件总线（需同时配置 Redis 与 PostgreSQL；关闭或单机 SQLite 时自动退化为内存模式）。</summary>
    public bool Enabled { get; set; }

    /// <summary>CAP 消费者组名（同组多副本竞争消费，不同微服务设为不同组名可广播消费）。</summary>
    public string DefaultGroupName { get; set; } = "blazorboilerplate";

    /// <summary>是否启用 CAP Dashboard 可视化监控面板。</summary>
    public bool EnableDashboard { get; set; } = true;

    /// <summary>CAP Dashboard 挂载路径（默认 /cap）。</summary>
    public string DashboardPath { get; set; } = "/cap";

    /// <summary>是否启用 CAP Dashboard 的 Kubernetes 服务发现（仅在 K8s 集群内开启，本地 Docker 保持 false）。</summary>
    public bool EnableK8sDiscovery { get; set; }
}
