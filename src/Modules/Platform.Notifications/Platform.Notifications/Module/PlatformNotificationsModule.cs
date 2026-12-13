using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

using Platform.Notifications.Application;

namespace Platform.Notifications;

/// <summary>
/// 站内通知模块入口（DDD + CQRS）。
/// 模块独立 NotificationDbContext（SQLite 独立文件 notifications.db），
/// 通知带已读状态；渠道配置支持邮件 / 短信 / Webhook 投递目标管理。
/// </summary>
public sealed class PlatformNotificationsModule : IModule, IConfigurable
{
    public string ConfigurationRoute => "/notifications";

    public void ConfigureServices(IServiceCollection services, IModuleContext context)
    {
        // 扫描本程序集：注册命令/查询 Handler
        services.AddSmartCqrs(typeof(PlatformNotificationsModule).Assembly, typeof(INotificationDbContext).Assembly);
        services.AddSmartCqrsEntityFramework();

        // 菜单公告器：manifest.menu → sf:menus 频道（Menus 模块订阅同步，BB 字符串频道范式）
        services.AddHostedService(sp => new ModuleMenuAnnouncer(context, sp.GetRequiredService<IChannelBus>(), sp.GetRequiredService<ILogger<ModuleMenuAnnouncer>>()));

        // 模块独立 NotificationDbContext 工厂（Provider/连接串与首装一致：SetupService data/setup.json）
        services.AddSingleton<Func<Infrastructure.NotificationDbContext>>(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            return () =>
            {
                var state = setup.GetState();
                if (!state.Installed)
                    throw new InvalidOperationException("系统尚未安装，数据库不可用");
                return new Infrastructure.NotificationDbContext(
                    DbOptionsFactory.Create<Infrastructure.NotificationDbContext>(
                        state.Provider, state.ConnectionString, setup.DataDirectory, "notifications.db"));
            };
        });

        // 请求作用域 NotificationDbContext（注入 IDispatcher 支持领域事件派发）+ INotificationDbContext 依赖倒置转发
        services.AddScoped(sp =>
        {
            var setup = sp.GetRequiredService<SetupService>();
            var state = setup.GetState();
            if (!state.Installed)
                throw new InvalidOperationException("系统尚未安装，数据库不可用");
            return new Infrastructure.NotificationDbContext(
                DbOptionsFactory.Create<Infrastructure.NotificationDbContext>(
                    state.Provider, state.ConnectionString, setup.DataDirectory, "notifications.db"),
                sp.GetService<IDispatcher>(), sp.GetService<Microsoft.AspNetCore.Http.IHttpContextAccessor>(),
                sp.GetService<DbContextTransactionRegistry>());
        });
        services.AddScoped<Application.INotificationDbContext>(sp => sp.GetRequiredService<Infrastructure.NotificationDbContext>());

        // 启动建库（幂等）
        services.AddHostedService<NotificationsSeedHostedService>();
    }

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task StopAcceptingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task DrainAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>启动建库种子（幂等）：EnsureCreated。</summary>
public sealed class NotificationsSeedHostedService(
    Func<Infrastructure.NotificationDbContext> dbFactory,
    ILogger<NotificationsSeedHostedService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var db = dbFactory();
            await db.Database.MigrateAsync(cancellationToken);
            logger.LogInformation("通知模块数据就绪（notifications.db）");
        }
        catch (Exception ex) when (ex is InvalidOperationException { Message: "系统尚未安装，数据库不可用" })
        {
            logger.LogInformation("系统未安装，通知建库跳过（首装向导完成后自动生效）");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
