using BlazorBoilerplate.Abstractions.Distributed;

namespace BlazorBoilerplate.Clustering.ModuleSync;

/// <summary>单机模式空实现：未配置 Redis 时自动启用，不执行任何对象存储上传或跨节点广播。</summary>
public sealed class NoOpClusterModuleSync : IClusterModuleSync
{
    public bool IsClusterEnabled => false;

    public string NodeId { get; } = $"{Environment.MachineName}:{Environment.ProcessId}";

    public Task PublishUploadAsync(string moduleId, string version, Stream zipStream, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task PublishLifecycleAsync(ClusterModuleSyncAction action, string moduleId, string version, CancellationToken ct = default)
        => Task.CompletedTask;

    public Task<IAsyncDisposable> SubscribeAsync(Func<ClusterModuleSyncEvent, CancellationToken, Task> handler, CancellationToken ct = default)
        => Task.FromResult<IAsyncDisposable>(NoOpDisposable.Instance);

    public Task<bool> PullPackageToDirectoryAsync(string moduleId, string version, string? packageStorageKey, string modulesRoot, CancellationToken ct = default)
        => Task.FromResult(false);

    public Task<IReadOnlyList<ClusterModulePackage>> SyncAllUploadedPackagesAsync(string modulesRoot, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<ClusterModulePackage>>([]);

    private sealed class NoOpDisposable : IAsyncDisposable
    {
        public static readonly NoOpDisposable Instance = new();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
