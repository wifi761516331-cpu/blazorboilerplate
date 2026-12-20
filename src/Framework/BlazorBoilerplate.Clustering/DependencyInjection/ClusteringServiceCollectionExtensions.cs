using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StackExchange.Redis;
using BlazorBoilerplate.Abstractions.EventBus;
using BlazorBoilerplate.Clustering.EventBus;

namespace BlazorBoilerplate.Clustering;

/// <summary>集群能力注册入口（Redis 单例连接 + 分布式 DataProtection + CAP 分布式事件总线）。</summary>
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

    /// <summary>
    /// 注册分布式事件总线：
    /// - 当 <c>EventBus:Enabled=true</c> 且已配置 Redis 与 PostgreSQL 连接串时，
    ///   启用 CAP（PostgreSQL Outbox + Redis Streams + 可选 Dashboard）；
    /// - 否则自动降级为进程内 <see cref="InMemoryDistributedEventBus"/>，单机开发零依赖。
    /// </summary>
    public static IServiceCollection AddDistributedEventBus(
        this IServiceCollection services,
        IConfiguration configuration,
        string? dbProvider,
        string? dbConnectionString)
    {
        var eventBusSection = configuration.GetSection(EventBusOptions.SectionName);
        services.Configure<EventBusOptions>(eventBusSection);

        var eventBusOptions = eventBusSection.Get<EventBusOptions>() ?? new EventBusOptions();
        var redisOptions = configuration.GetSection(RedisOptions.SectionName).Get<RedisOptions>() ?? new RedisOptions();

        services.TryAddSingleton<IDistributedEventRouter, DistributedEventRouter>();

        var canUseCap = eventBusOptions.Enabled
            && redisOptions.IsEnabled
            && string.Equals(dbProvider, "postgresql", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(dbConnectionString);

        if (!canUseCap)
        {
            services.TryAddSingleton<IDistributedEventBus, InMemoryDistributedEventBus>();
            return services;
        }

        services.AddTransient<CapEventBridge>();
        services.AddCap(x =>
        {
            x.UsePostgreSql(dbConnectionString!);
            x.UseRedis(redisOptions.ConnectionString);
            x.DefaultGroupName = eventBusOptions.DefaultGroupName;
            if (eventBusOptions.EnableDashboard)
            {
                x.UseDashboard(d => d.PathMatch = eventBusOptions.DashboardPath);
                if (eventBusOptions.EnableK8sDiscovery)
                {
                    x.UseK8sDiscovery(opt => opt.ShowOnlyExplicitVisibleNodes = true);
                }
            }
        });

        services.TryAddSingleton<IDistributedEventBus, CapDistributedEventBus>();
        return services;
    }
}
