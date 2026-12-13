using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Cqrs;
using BlazorBoilerplate.Persistence;

using Platform.Settings.Application;

namespace Platform.Settings;

/// <summary>系统设置模块入口（DDD + CQRS）。</summary>
public sealed class PlatformSettingsModule : IModule
{
    public void ConfigureServices(IServiceCollection services, IModuleContext context)
    {
        services.AddSmartCqrs(typeof(PlatformSettingsModule).Assembly, typeof(SettingDto).Assembly);
        services.AddSmartCqrsEntityFramework();
        services.AddHostedService(sp => new ModuleMenuAnnouncer(context, sp.GetRequiredService<IChannelBus>(), sp.GetRequiredService<ILogger<ModuleMenuAnnouncer>>()));
        services.AddSingleton<Func<PlatformDbContext>>(sp =>
        {
            var configuration = sp.GetRequiredService<IConfiguration>();
            return () => PersistenceServiceCollectionExtensions.CreateDbContext(configuration, sp);
        });
        services.AddScoped<IPlatformDbContext>(sp => sp.GetRequiredService<Func<PlatformDbContext>>()());
        services.AddHostedService<SettingsSeedHostedService>();
    }

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StopAcceptingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task DrainAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>启动时补充默认平台配置项（幂等：已存在的键绝不覆盖）。</summary>
public sealed class SettingsSeedHostedService(
    Func<PlatformDbContext> dbFactory,
    ILogger<SettingsSeedHostedService> logger) : Microsoft.Extensions.Hosting.IHostedService
{
    private static readonly (string Key, string Value)[] Defaults =
    [
        ("Platform.SiteTitle", "轻搭平台"),
        ("Platform.Copyright", "2026 轻搭平台"),
        ("Platform.NavTheme", "dark"),
        ("Platform.Layout", "side"),
        ("Platform.PrimaryColor", "daybreak")
    ];

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var db = dbFactory();
            await db.Database.MigrateAsync(cancellationToken);
            var existingKeys = db.Settings.Select(s => s.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var added = 0;
            foreach (var (key, value) in Defaults)
            {
                if (existingKeys.Contains(key)) continue;
                db.Settings.Add(new PlatformSetting { Key = key, Value = value });
                added++;
            }
            if (added > 0)
            {
                await db.SaveChangesAsync(cancellationToken);
                logger.LogInformation("系统设置默认项已补充（新增 {Count} 项）", added);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogInformation("系统设置默认项同步跳过：{Message}", ex.Message);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
