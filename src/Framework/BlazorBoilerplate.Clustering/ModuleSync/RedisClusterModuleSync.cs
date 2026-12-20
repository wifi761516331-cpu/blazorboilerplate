using System.Text.Json;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using BlazorBoilerplate.Abstractions.Distributed;
using BlazorBoilerplate.Abstractions.FileStorage;

namespace BlazorBoilerplate.Clustering.ModuleSync;

/// <summary>
/// 集群级模块热同步实现（Redis Pub/Sub + 共享对象存储 IFileStore/MinIO）：
/// - 上传模块包时将 .zip 写入共享对象存储，在 Redis Hash 记录索引，并通过 Pub/Sub 广播给全集群所有副本；
/// - 启用/卸载模块时通过 Pub/Sub 广播给所有 API / Worker / Web 副本实时热同步；
/// - 新副本启动时自动按 Redis Hash 索引拉取已上传模块包，防止 Pod 重启/扩容丢失热上传模块。
/// 模块包定位符格式为 <c>provider|key</c>，下载时严格按上传时的 provider 路由。
/// </summary>
public sealed class RedisClusterModuleSync(
    IConnectionMultiplexer redis,
    ILogger<RedisClusterModuleSync> logger,
    IFileStore? fileStore = null) : IClusterModuleSync
{
    private const string SyncChannelName = "bb:cluster:modules:sync";
    private const string PackagesHashKey = "bb:cluster:modules:packages";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public bool IsClusterEnabled => true;

    public string NodeId { get; } = $"{Environment.MachineName}:{Guid.NewGuid().ToString("N")[..8]}";

    public async Task PublishUploadAsync(string moduleId, string version, Stream zipStream, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentNullException.ThrowIfNull(zipStream);

        string? locator = null;
        if (fileStore is not null)
        {
            if (zipStream.CanSeek)
                zipStream.Position = 0;

            var fileName = $"{moduleId}-{version}.zip";
            // 使用保留来源 cluster-modules：文件管理模块会忽略登记，模块包不会出现在用户文件列表
            var fileRef = await fileStore.UploadAsync(
                fileName,
                "application/zip",
                zipStream,
                externalFile: new ExternalFileDescriptor(
                    Guid.CreateVersion7(), ExternalFileSources.ClusterModules, fileName),
                ct: ct);

            locator = $"{fileRef.Provider}|{fileRef.Key}";
            await redis.GetDatabase().HashSetAsync(PackagesHashKey, PackageField(moduleId, version), locator);
            logger.LogInformation("[ClusterModuleSync] 模块包已持久化到共享存储：{Id}@{Version} -> {Locator}",
                moduleId, version, locator);
        }
        else
        {
            logger.LogWarning("[ClusterModuleSync] 未注册 IFileStore，跳过上传模块包到共享存储：{Id}@{Version}",
                moduleId, version);
        }

        await PublishEventAsync(new ClusterModuleSyncEvent(
            ClusterModuleSyncAction.Upload, moduleId, version, locator, NodeId, DateTimeOffset.UtcNow));
    }

    public async Task PublishLifecycleAsync(ClusterModuleSyncAction action, string moduleId, string version, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);

        string? locator = null;
        if (action == ClusterModuleSyncAction.Load)
        {
            var val = await redis.GetDatabase().HashGetAsync(PackagesHashKey, PackageField(moduleId, version));
            if (val.HasValue)
                locator = val.ToString();
        }

        await PublishEventAsync(new ClusterModuleSyncEvent(
            action, moduleId, version, locator, NodeId, DateTimeOffset.UtcNow));
    }

    public async Task<IAsyncDisposable> SubscribeAsync(
        Func<ClusterModuleSyncEvent, CancellationToken, Task> handler,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(handler);

        var channel = RedisChannel.Literal(SyncChannelName);
        var queue = await redis.GetSubscriber().SubscribeAsync(channel);

        queue.OnMessage(async msg =>
        {
            if (!msg.Message.HasValue) return;
            try
            {
                var evt = JsonSerializer.Deserialize<ClusterModuleSyncEvent>(msg.Message.ToString(), JsonOptions);
                if (evt is null) return;
                if (string.Equals(evt.SourceNode, NodeId, StringComparison.Ordinal))
                    return; // 过滤本节点发出的回环消息

                logger.LogInformation("[ClusterModuleSync] 收到跨节点同步事件：{Action} {Id}@{Version}（来源={Source}，本节点={Self}）",
                    evt.Action, evt.ModuleId, evt.Version, evt.SourceNode, NodeId);
                await handler(evt, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "[ClusterModuleSync] 处理跨节点模块热同步消息失败");
            }
        });

        logger.LogInformation("[ClusterModuleSync] 已订阅 Redis 集群模块热同步频道：{Channel}（节点={NodeId}）",
            SyncChannelName, NodeId);

        return new SubscriptionHandle(queue);
    }

    public async Task<bool> PullPackageToDirectoryAsync(
        string moduleId,
        string version,
        string? packageStorageKey,
        string modulesRoot,
        CancellationToken ct = default)
    {
        if (fileStore is null)
        {
            logger.LogWarning("[ClusterModuleSync] 未注册 IFileStore，无法拉取模块包 {Id}@{Version}", moduleId, version);
            return false;
        }

        var locator = packageStorageKey;
        if (string.IsNullOrWhiteSpace(locator))
        {
            var val = await redis.GetDatabase().HashGetAsync(PackagesHashKey, PackageField(moduleId, version));
            locator = val.HasValue ? val.ToString() : null;
        }

        if (!TryParseLocator(locator, out var provider, out var key))
            return false;

        var fileRef = new FileRef(key, provider, $"{moduleId}-{version}.zip", "application/zip", 0);
        await using var stream = await fileStore.DownloadAsync(fileRef, ct);
        if (stream is null)
        {
            logger.LogWarning("[ClusterModuleSync] 共享存储中未找到模块包：{Locator}", locator);
            return false;
        }

        // S3 流可能不支持 Seek，缓冲到内存流再由 ZipArchive 解压
        await using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, ct);
        ms.Position = 0;

        ModulePackageExtractor.ExtractToModuleDirectory(ms, modulesRoot, moduleId, version);
        logger.LogInformation("[ClusterModuleSync] 已从共享存储拉取并解压模块包：{Id}@{Version} -> {Root}",
            moduleId, version, modulesRoot);
        return true;
    }

    public async Task<IReadOnlyList<ClusterModulePackage>> SyncAllUploadedPackagesAsync(string modulesRoot, CancellationToken ct = default)
    {
        if (fileStore is null)
            return [];

        var entries = await redis.GetDatabase().HashGetAllAsync(PackagesHashKey);
        var synced = new List<ClusterModulePackage>();
        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            var field = entry.Name.ToString();
            var sep = field.IndexOf(':');
            if (sep <= 0 || sep >= field.Length - 1)
                continue;

            var moduleId = field[..sep];
            var version = field[(sep + 1)..];
            if (File.Exists(Path.Combine(modulesRoot, moduleId, version, "manifest.json")))
                continue; // 本机镜像或目录已存在该版本，跳过重复拉取

            try
            {
                if (await PullPackageToDirectoryAsync(moduleId, version, entry.Value.ToString(), modulesRoot, ct))
                    synced.Add(new ClusterModulePackage(moduleId, version));
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "[ClusterModuleSync] 启动同步模块包失败：{Id}@{Version}", moduleId, version);
            }
        }

        if (synced.Count > 0)
            logger.LogInformation("[ClusterModuleSync] 节点启动完成：从共享存储补齐 {Count} 个集群已上传模块", synced.Count);

        return synced;
    }

    private async Task PublishEventAsync(ClusterModuleSyncEvent evt)
    {
        var payload = JsonSerializer.Serialize(evt, JsonOptions);
        await redis.GetSubscriber().PublishAsync(RedisChannel.Literal(SyncChannelName), payload);
        logger.LogInformation("[ClusterModuleSync] 已广播事件：{Action} {Id}@{Version}（来源={NodeId}）",
            evt.Action, evt.ModuleId, evt.Version, evt.SourceNode);
    }

    private static bool TryParseLocator(string? locator, out string provider, out string key)
    {
        provider = key = "";
        if (string.IsNullOrWhiteSpace(locator)) return false;
        var sep = locator.IndexOf('|');
        if (sep <= 0 || sep >= locator.Length - 1) return false;
        provider = locator[..sep];
        key = locator[(sep + 1)..];
        return true;
    }

    private static string PackageField(string moduleId, string version) => $"{moduleId.Trim()}:{version.Trim()}";

    private sealed class SubscriptionHandle(ChannelMessageQueue queue) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await queue.UnsubscribeAsync();
    }
}
