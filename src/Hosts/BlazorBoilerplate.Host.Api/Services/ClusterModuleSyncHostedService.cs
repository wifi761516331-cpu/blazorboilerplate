using Microsoft.AspNetCore.Mvc.ApplicationParts;
using BlazorBoilerplate.Abstractions.Distributed;
using BlazorBoilerplate.ModuleRuntime;

namespace BlazorBoilerplate.Host.Api.Services;

/// <summary>
/// API 宿主集群模块热同步后台服务：
/// - 单机模式（<see cref="IClusterModuleSync.IsClusterEnabled"/> = false）立即返回，零开销；
/// - 集群模式启动时从共享对象存储补齐已上传模块，并订阅 Redis Pub/Sub 实时同步其他副本发起的上传/加载/卸载操作。
/// </summary>
public sealed class ClusterModuleSyncHostedService(
    IClusterModuleSync clusterSync,
    ModuleRuntimeHost runtime,
    ApplicationPartManager partManager,
    ILogger<ClusterModuleSyncHostedService> logger) : IHostedService
{
    private IAsyncDisposable? _subscription;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!clusterSync.IsClusterEnabled)
            return;

        try
        {
            var synced = await clusterSync.SyncAllUploadedPackagesAsync(runtime.Catalog.RootDirectory, cancellationToken);
            if (synced.Count > 0)
            {
                runtime.Catalog.Rescan();
                // 新副本/重启副本：补齐的模块包若在集群里处于运行态，同步热加载（已加载则跳过）
                foreach (var package in synced)
                    await TryLoadAsync(package.ModuleId, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "[ClusterModuleSync/Api] 启动补齐共享模块包失败（不影响已内置模块）");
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

    private async Task TryLoadAsync(string moduleId, CancellationToken ct)
    {
        if (runtime.Loaded.ContainsKey(moduleId))
            return;

        var descriptor = runtime.Catalog.Find(moduleId);
        if (descriptor is null)
        {
            logger.LogWarning("[ClusterModuleSync/Api] 跨节点热加载跳过：未找到模块 {Id}", moduleId);
            return;
        }

        var loaded = runtime.Load(descriptor, null, partManager);
        await runtime.StartAsync(loaded, ct);
        logger.LogInformation("[ClusterModuleSync/Api] 本副本已同步热加载模块 {Id}@{Version}",
            moduleId, descriptor.Manifest.Version);
    }

    private async Task HandleEventAsync(ClusterModuleSyncEvent evt, CancellationToken ct)
    {
        switch (evt.Action)
        {
            case ClusterModuleSyncAction.Upload:
                await clusterSync.PullPackageToDirectoryAsync(
                    evt.ModuleId, evt.Version, evt.PackageStorageKey, runtime.Catalog.RootDirectory, ct);
                runtime.Catalog.Rescan();
                break;

            case ClusterModuleSyncAction.Load:
                if (runtime.Catalog.Find(evt.ModuleId) is null)
                {
                    await clusterSync.PullPackageToDirectoryAsync(
                        evt.ModuleId, evt.Version, evt.PackageStorageKey, runtime.Catalog.RootDirectory, ct);
                    runtime.Catalog.Rescan();
                }

                await TryLoadAsync(evt.ModuleId, ct);
                break;

            case ClusterModuleSyncAction.Unload:
                if (!runtime.Loaded.ContainsKey(evt.ModuleId))
                    return;

                await runtime.UnloadAsync(evt.ModuleId, partManager, ct);
                logger.LogInformation("[ClusterModuleSync/Api] 本副本已同步热卸载模块 {Id}", evt.ModuleId);
                break;
        }
    }
}
