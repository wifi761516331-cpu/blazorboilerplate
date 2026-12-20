using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StackExchange.Redis;

namespace BlazorBoilerplate.Clustering;

/// <summary>集群能力注册入口（Redis 单例连接 + 分布式 DataProtection 密钥持久化）。</summary>
public static class ClusteringServiceCollectionExtensions
{
    /// <summary>
    /// 注册集群基础设施：当 <c>Redis:ConnectionString</c> 非空时，注册共享
    /// <see cref="IConnectionMultiplexer"/> 并将 ASP.NET Core DataProtection 密钥持久化到 Redis；
    /// 留空时保持零副作用（单机模式）。
    /// </summary>
    public static IServiceCollection AddClustering(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var section = configuration.GetSection(RedisOptions.SectionName);
        services.Configure<RedisOptions>(section);

        var options = section.Get<RedisOptions>() ?? new RedisOptions();
        if (!options.IsEnabled)
            return services;

        var redisConfig = ConfigurationOptions.Parse(options.ConnectionString);
        redisConfig.AbortOnConnectFail = false;

        // 进程级共享单一 ConnectionMultiplexer，避免多处各自建连
        var multiplexer = ConnectionMultiplexer.Connect(redisConfig);
        services.TryAddSingleton<IConnectionMultiplexer>(multiplexer);

        services.AddDataProtection()
            .SetApplicationName(options.ApplicationName)
            .PersistKeysToStackExchangeRedis(multiplexer, options.DataProtectionKeysKey);

        return services;
    }
}
