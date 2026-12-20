using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using BlazorBoilerplate.Abstractions.Notifications;
using BlazorBoilerplate.Clustering;
using StackExchange.Redis;

namespace BlazorBoilerplate.NotificationDelivery;

public static class NotificationDeliveryServiceCollectionExtensions
{
    /// <summary>
    /// 注册平台实时通知能力：SignalR + 通道注册表 + 路由器 + 内置 SignalRChannel。
    /// 零持久化。发布方注入 INotificationNotifier，扩展方注入 INotificationChannelRegistry。
    /// </summary>
    public static IServiceCollection AddNotificationDelivery(this IServiceCollection services,
        IConfiguration? config = null)
    {
        var signalRBuilder = services.AddSignalR();
        ConfigureRedisBackplane(signalRBuilder, config);

        if (config is not null)
            services.Configure<NotificationDeliveryOptions>(config.GetSection("BlazorBoilerplate:NotificationDelivery"));
        else
            services.TryAddSingleton<IOptions<NotificationDeliveryOptions>>(
                new OptionsWrapper<NotificationDeliveryOptions>(new NotificationDeliveryOptions()));

        // 内置 SignalR 通道：宿主级，IEnumerable<INotificationChannel> 的一员
        services.TryAddEnumerable(ServiceDescriptor.Singleton<INotificationChannel, SignalRChannel>());

        // 注册表构造时收集全部宿主级通道（含上面内置 + AddNotificationChannel<T> 的）
        services.TryAddSingleton<NotificationChannelRegistry>();
        services.TryAddSingleton<INotificationChannelRegistry>(sp => sp.GetRequiredService<NotificationChannelRegistry>());

        // 发布门面
        services.TryAddSingleton<INotificationNotifier, NotificationDispatcher>();
        return services;
    }

    /// <summary>
    /// 宿主级扩展点：注册一种投递通道（moduleId=null，不随模块卸载）。
    /// 去重且不去错（TryAddEnumerable 按实现类型去重）。
    /// 模块运行期贡献通道不走这里——用 INotificationChannelRegistry.Register(channel, moduleId)。
    /// </summary>
    public static IServiceCollection AddNotificationChannel<T>(this IServiceCollection services)
        where T : class, INotificationChannel
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<INotificationChannel, T>());
        return services;
    }

    private static void ConfigureRedisBackplane(
        Microsoft.AspNetCore.SignalR.ISignalRServerBuilder signalRBuilder,
        IConfiguration? config)
    {
        var redis = config?.GetSection(RedisOptions.SectionName).Get<RedisOptions>();
        if (redis is not { IsEnabled: true })
            return;

        signalRBuilder.AddStackExchangeRedis(redis.ConnectionString, options =>
        {
            options.Configuration.ChannelPrefix = RedisChannel.Literal(redis.SignalRChannelPrefix);
            options.Configuration.AbortOnConnectFail = false;
        });
    }
}
