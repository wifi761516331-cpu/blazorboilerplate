using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Abstractions.FileStorage;

namespace BlazorBoilerplate.FileStorage;

/// <summary>平台文件存储注册扩展：注册 provider 与路由单例，供宿主与模块桥接使用。</summary>
public static class FileStorageServiceCollectionExtensions
{
    public const string DataDirectoryKey = "BlazorBoilerplate:DataDirectory";

    /// <summary>
    /// 注册平台文件存储。
    /// </summary>
    /// <param name="services">DI 容器。</param>
    /// <param name="configuration">平台配置。</param>
    /// <param name="contentRootPath">宿主内容根目录：未配置数据目录时回退到 {contentRootPath}/data。</param>
    public static IServiceCollection AddSmartFileStorage(
        this IServiceCollection services, IConfiguration configuration, string? contentRootPath = null)
    {
        services.AddOptions<FileStorageOptions>()
            .Bind(configuration.GetSection(FileStorageOptions.SectionName));

        var dataDirectory = PlatformDataDirectory.Resolve(
            configuration, contentRootPath ?? Directory.GetCurrentDirectory());

        // 具体 provider 注册为单例（不作为 IFileStore 暴露，避免 Router 工厂递归解析自身）。
        services.TryAddSingleton(sp =>
            new LocalFileProvider(dataDirectory,
                sp.GetRequiredService<IOptions<FileStorageOptions>>().Value.Local.RootPath));
        services.TryAddSingleton(sp =>
            new S3FileProvider(sp.GetRequiredService<IOptions<FileStorageOptions>>()));

        // 唯一对外的 IFileStore = 路由器；provider 以工厂传入，按需构造。
        // 默认 local 时 S3FileProvider 永不实例化 → 不触发 AWS 凭据链/IMDS 探测。
        services.TryAddSingleton<IFileStore>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<FileStorageOptions>>().Value;
            var factories = new Dictionary<string, Func<IFileStore>>(StringComparer.OrdinalIgnoreCase)
            {
                [LocalFileProvider.ProviderName] = () => sp.GetRequiredService<LocalFileProvider>(),
                [S3FileProvider.ProviderName] = () => sp.GetRequiredService<S3FileProvider>(),
            };
            return new FileStoreRouter(factories, opts, sp.GetService<BlazorBoilerplate.Abstractions.IChannelBus>());
        });

        return services;
    }
}
