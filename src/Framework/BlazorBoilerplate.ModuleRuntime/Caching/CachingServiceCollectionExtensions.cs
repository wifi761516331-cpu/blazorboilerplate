using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using BlazorBoilerplate.Abstractions.Caching;

namespace BlazorBoilerplate.ModuleRuntime.Caching;

/// <summary>缓存层注册扩展：进程缓存 + 请求级缓存，均由宿主注册并桥接给模块容器。</summary>
public static class CachingServiceCollectionExtensions
{
    public static IServiceCollection AddCaching(this IServiceCollection services, IConfiguration? configuration = null)
    {
        var options = services.AddOptions<CacheManagerOptions>();
        if (configuration is not null)
            options.Bind(configuration.GetSection(CacheManagerOptions.SectionName));

        services.AddMemoryCache();
        services.TryAddSingleton<ICacheManager, MemoryCacheManager>();
        services.TryAddSingleton<IPerRequestCache, PerRequestCache>();
        return services;
    }
}
