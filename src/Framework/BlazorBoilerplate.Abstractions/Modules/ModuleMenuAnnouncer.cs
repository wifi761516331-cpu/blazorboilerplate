using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BlazorBoilerplate.Abstractions;

/// <summary>
/// 平台统一模块菜单公告器：
/// 启动时将模块 manifest 的 displayOrder 与 menu 节发布到 sf:menus/upsert/{moduleId}，
/// 停机时发布 sf:menus/remove/{moduleId}，由菜单模块订阅后同步 admin-sidebar。
/// </summary>
public sealed class ModuleMenuAnnouncer(IModuleContext context, IChannelBus bus, ILogger<ModuleMenuAnnouncer> logger)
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
        logger.LogInformation("[菜单公告] 模块 {ModuleId} 发布 remove：频道 {Channel}",
            context.Manifest.Id, $"sf:menus/remove/{context.Manifest.Id}");
        return bus.PublishAsync($"sf:menus/remove/{context.Manifest.Id}", "", cancellationToken);
    }
}

