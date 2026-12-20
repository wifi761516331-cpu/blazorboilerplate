namespace BlazorBoilerplate.Abstractions.Distributed;

/// <summary>集群模块热同步操作类型。</summary>
public enum ClusterModuleSyncAction
{
    /// <summary>上传新模块包到共享存储并通知全集群解压重扫。</summary>
    Upload = 0,

    /// <summary>通知全集群热加载并启动指定模块。</summary>
    Load = 1,

    /// <summary>通知全集群热卸载指定模块。</summary>
    Unload = 2
}

/// <summary>跨节点广播的模块热同步事件载荷。</summary>
public sealed record ClusterModuleSyncEvent(
    ClusterModuleSyncAction Action,
    string ModuleId,
    string Version,
    string? PackageStorageKey,
    string SourceNode,
    DateTimeOffset TimestampUtc);

/// <summary>共享存储中已上传的模块包标识。</summary>
public sealed record ClusterModulePackage(string ModuleId, string Version);

/// <summary>
/// 集群级模块热同步契约：
/// - 集群模式（已配置 Redis）：将上传的模块 .zip 持久化到共享对象存储（如 MinIO/S3），
///   通过 Redis Pub/Sub 广播给所有 API / Worker / Web 副本实时热同步，并在新副本启动时自动拉取；
/// - 单机模式（未配置 Redis）：自动降级为空实现（<see cref="IsClusterEnabled"/> = <c>false</c>），零开销、零外部依赖。
/// </summary>
public interface IClusterModuleSync
{
    /// <summary>是否启用了集群级模块热同步（单机模式为 false）。</summary>
    bool IsClusterEnabled { get; }

    /// <summary>当前节点唯一标识（默认取容器/机器名 + 进程短 ID）。</summary>
    string NodeId { get; }

    /// <summary>上传模块包到共享存储并广播给集群内其他节点（单机模式空操作）。</summary>
    Task PublishUploadAsync(string moduleId, string version, Stream zipStream, CancellationToken ct = default);

    /// <summary>广播模块热加载或热卸载事件给集群内其他节点（单机模式空操作）。</summary>
    Task PublishLifecycleAsync(ClusterModuleSyncAction action, string moduleId, string version, CancellationToken ct = default);

    /// <summary>订阅集群内其他节点发来的模块热同步事件（自动过滤本节点发出的回环消息）。</summary>
    Task<IAsyncDisposable> SubscribeAsync(Func<ClusterModuleSyncEvent, CancellationToken, Task> handler, CancellationToken ct = default);

    /// <summary>从共享存储拉取指定模块包并安全解压到目标模块根目录。</summary>
    Task<bool> PullPackageToDirectoryAsync(string moduleId, string version, string? packageStorageKey, string modulesRoot, CancellationToken ct = default);

    /// <summary>节点启动时将集群已上传的全部模块包同步到本机模块目录（防 Pod 重启或扩容丢模块），返回本次新补齐的模块包。</summary>
    Task<IReadOnlyList<ClusterModulePackage>> SyncAllUploadedPackagesAsync(string modulesRoot, CancellationToken ct = default);
}
