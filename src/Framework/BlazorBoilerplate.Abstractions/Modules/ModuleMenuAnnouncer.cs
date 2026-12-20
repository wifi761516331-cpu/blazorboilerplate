using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BlazorBoilerplate.Abstractions;

/// <summary>模块菜单公告器注册扩展（避免 AddHostedService 内部 TryAddEnumerable 去重，并自动传入宿主生命周期）。</summary>
public static class ModuleMenuAnnouncerServiceCollectionExtensions
{
    public static IServiceCollection AddModuleMenuAnnouncer(this IServiceCollection services, IModuleContext context)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(context);

        return services.AddSingleton<IHostedService>(sp => new ModuleMenuAnnouncer(
            context,
            sp.GetRequiredService<IChannelBus>(),
            sp.GetRequiredService<ILogger<ModuleMenuAnnouncer>>(),
            sp.GetService<IHostApplicationLifetime>()));
    }
}

/// <summary>
/// 平台统一模块菜单公告器：
/// 启动时将模块 manifest 的 displayOrder 与 menu 节发布到 sf:menus/upsert/{moduleId}，
/// 动态卸载时发布 sf:menus/remove/{moduleId}，由菜单模块订阅后同步 admin-sidebar。
/// 宿主停机（如 K8s 滚动更新/Pod 终止）时自动跳过 remove，避免旧 Pod 退出误删共享数据库菜单。
/// </summary>
public sealed class ModuleMenuAnnouncer(
    IModuleContext context,
    IChannelBus bus,
    ILogger<ModuleMenuAnnouncer> logger,
    IHostApplicationLifetime? hostLifetime = null)
    : IHostedService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var items = context.Manifest.Menu;
        if (items.Length == 0)
        {
            logger.LogInformation("[菜单公告] 模块 {ModuleId} manifest.menu 为空，跳过公告", context.Manifest.Id);
            return Task.CompletedTask;
        }

        var payload = JsonSerializer.Serialize(new { order = context.Manifest.DisplayOrder, items }, JsonOptions);
        logger.LogInformation("[菜单公告] 模块 {ModuleId} 发布 upsert：频道 {Channel}，{Count} 项（order={Order}）",
            context.Manifest.Id, $"sf:menus/upsert/{context.Manifest.Id}", items.Length, context.Manifest.DisplayOrder);
        return bus.PublishAsync($"sf:menus/upsert/{context.Manifest.Id}", payload, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        if (hostLifetime?.ApplicationStopping.IsCancellationRequested == true
            || hostLifetime?.ApplicationStopped.IsCancellationRequested == true)
        {
            logger.LogInformation("[菜单公告] 宿主停机中，跳过移除模块 {ModuleId} 菜单（保护多副本共享数据库）",
                context.Manifest.Id);
            return Task.CompletedTask;
        }

        logger.LogInformation("[菜单公告] 模块 {ModuleId} 发布 remove：频道 {Channel}",
            context.Manifest.Id, $"sf:menus/remove/{context.Manifest.Id}");
        return bus.PublishAsync($"sf:menus/remove/{context.Manifest.Id}", "", cancellationToken);
    }
}

