using BlazorBoilerplate.Abstractions.Distributed;

namespace BlazorBoilerplate.Host.Web.Services;

/// <summary>
/// Web 宿主集群模块前端热同步后台服务：
/// - 单机模式（<see cref="IClusterModuleSync.IsClusterEnabled"/> = false）立即返回，零开销；
/// - 集群模式启动时从共享对象存储（MinIO/S3）补齐热上传模块，并订阅 Redis Pub/Sub 同步所有 Web 副本的 RCL 装卸。
/// </summary>
public sealed class ClusterWebModuleSyncHostedService(
    IClusterModuleSync clusterSync,
    ModuleFrontendLoader frontendLoader,
    ILogger<ClusterWebModuleSyncHostedService> logger) : IHostedService
{
    private IAsyncDisposable? _subscription;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!clusterSync.IsClusterEnabled)
            return;

        try
        {
            var synced = await clusterSync.SyncAllUploadedPackagesAsync(frontendLoader.ModulesRoot, cancellationToken);
            // 仅补齐新拉取模块的前端（LoadOne 幂等，已加载则直接返回），避免对已加载程序集重复注册
            foreach (var package in synced)
                frontendLoader.LoadOne(package.ModuleId);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[ClusterModuleSync/Web] 启动补齐共享模块包失败（不影响已内置前端模块）");
        }

        _subscription = await clusterSync.SubscribeAsync(HandleEventAsync, cancellationToken);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_subscription is not null)
        {
            await _subscription.DisposeAsync();
            _subscription = null;
        }
    }

    private async Task HandleEventAsync(ClusterModuleSyncEvent evt, CancellationToken ct)
    {
        switch (evt.Action)
        {
            case ClusterModuleSyncAction.Upload:
                await clusterSync.PullPackageToDirectoryAsync(
                    evt.ModuleId, evt.Version, evt.PackageStorageKey, frontendLoader.ModulesRoot, ct);
                break;

            case ClusterModuleSyncAction.Load:
                if (!frontendLoader.LoadOne(evt.ModuleId))
                {
                    await clusterSync.PullPackageToDirectoryAsync(
                        evt.ModuleId, evt.Version, evt.PackageStorageKey, frontendLoader.ModulesRoot, ct);
                    frontendLoader.LoadOne(evt.ModuleId);
                }
                break;

            case ClusterModuleSyncAction.Unload:
                frontendLoader.UnloadOne(evt.ModuleId);
                break;
        }
    }
}
