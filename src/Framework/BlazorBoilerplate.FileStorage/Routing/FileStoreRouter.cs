using System.Collections.Concurrent;
using System.Text.Json;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Abstractions.FileStorage;

namespace BlazorBoilerplate.FileStorage;

/// <summary>
/// provider 路由：Upload 按指定/默认 provider 分发；Download/Delete/Exists/Url 一律按 FileRef.Provider 分发，
/// 保证切换默认 provider 后历史文件仍按原 provider 读写（平滑迁移）。
/// provider 实例按需懒加载：默认 local 时绝不构造 S3 客户端（避免 AWS 默认凭据链探测 IMDS）。
/// </summary>
public sealed class FileStoreRouter : IFileStore
{
    private readonly IReadOnlyDictionary<string, Func<IFileStore>> _factories;
    // Router 是单例，会被并发请求首次解析 provider：必须用线程安全字典，避免并发写损坏。
    private readonly ConcurrentDictionary<string, IFileStore> _resolved = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _defaultProvider;
    private readonly IChannelBus? _channelBus;
    private const string DefaultSourceModule = "files";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <param name="factories">provider 名 → 实例工厂（懒加载）。</param>
    /// <param name="channelBus">可选频道总线；每次上传都发布登记事件（未安装文件模块时无订阅者）。</param>
    public FileStoreRouter(IReadOnlyDictionary<string, Func<IFileStore>> factories, FileStorageOptions options,
        IChannelBus? channelBus = null)
    {
        _channelBus = channelBus;
        _factories = new Dictionary<string, Func<IFileStore>>(factories, StringComparer.OrdinalIgnoreCase);
        var configured = string.IsNullOrWhiteSpace(options.Default) ? LocalFileProvider.ProviderName : options.Default;
        if (!_factories.ContainsKey(configured))
            throw new InvalidOperationException(
                $"文件存储默认 provider '{configured}' 未注册（可用：{string.Join(", ", _factories.Keys)}）。");
        _defaultProvider = configured;
    }

    /// <summary>测试友好的重载：直接传已构造的实例。</summary>
    public FileStoreRouter(IEnumerable<IFileStore> stores, FileStorageOptions options, IChannelBus? channelBus = null)
        : this(stores.ToDictionary(s => s.DefaultProvider, s => (Func<IFileStore>)(() => s)), options, channelBus)
    {
    }

    public string DefaultProvider => _defaultProvider;

    public async Task<FileRef> UploadAsync(string fileName, string contentType, Stream content,
        string? key = null, string? provider = null,
        ExternalFileDescriptor? externalFile = null, CancellationToken ct = default)
    {
        var store = Resolve(provider ?? _defaultProvider);
        var file = await store.UploadAsync(fileName, contentType, content, key, provider: null, ct: ct);

        // 默认登记：未传描述时按默认规则生成，使所有上传都能被文件模块记账；
        // 未安装文件模块时没有订阅者，事件不落任何数据库。
        if (_channelBus is not null)
        {
            var descriptor = externalFile ?? new ExternalFileDescriptor(
                Guid.CreateVersion7(), DefaultSourceModule, fileName);
            var record = new ExternalFileRecord(
                descriptor.Id, descriptor.Name, file.ContentType, file.SizeBytes,
                file.Key, file.Provider, descriptor.SourceModule, descriptor.OwnerUserId);
            await _channelBus.PublishAsync(
                ExternalFileChannels.Register(descriptor.SourceModule, descriptor.Id),
                JsonSerializer.Serialize(record, JsonOptions),
                CancellationToken.None);
        }

        return file;
    }

    public Task<Stream?> DownloadAsync(FileRef file, CancellationToken ct = default) =>
        Resolve(file.Provider).DownloadAsync(file, ct);

    public Task DeleteAsync(FileRef file, CancellationToken ct = default) =>
        Resolve(file.Provider).DeleteAsync(file, ct);

    public Task<bool> ExistsAsync(FileRef file, CancellationToken ct = default) =>
        Resolve(file.Provider).ExistsAsync(file, ct);

    public string? GetPublicUrl(FileRef file, TimeSpan? expiresIn = null) =>
        Resolve(file.Provider).GetPublicUrl(file, expiresIn);

    private IFileStore Resolve(string provider)
    {
        if (_resolved.TryGetValue(provider, out var cached))
            return cached;
        if (!_factories.TryGetValue(provider, out var factory))
            throw new InvalidOperationException($"文件存储 provider '{provider}' 未注册。");
        // 并发下 factory 可能执行多次，但工厂返回的是 DI 单例、无副作用，取其一是安全的。
        return _resolved.GetOrAdd(provider, _ => factory());
    }
}
