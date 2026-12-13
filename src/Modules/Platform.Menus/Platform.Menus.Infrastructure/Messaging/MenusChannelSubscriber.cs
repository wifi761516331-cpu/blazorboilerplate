using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions;
using BlazorBoilerplate.Persistence;
using Platform.Menus.Infrastructure;

namespace Platform.Menus.Infrastructure;

/// <summary>
/// 菜单频道订阅器（BB 字符串频道范式）：
/// 订阅 <c>sf:menus/</c> 前缀频道，把各模块公告的菜单载荷（manifest.menu 节的 JSON）
/// 同步进 admin-sidebar 系统菜单——发布方（各模块 ManifestMenuAnnouncer）与订阅方零类型耦合，
/// 不扫描发布方程序集，宿主不参与。
/// 启动时以 core 伪模块身份同步宿主核心页面（Web 宿主不是模块，没有公告者）。
/// </summary>
public sealed class MenusChannelSubscriber(
    IChannelBus bus,
    Func<MenuDbContext> dbFactory,
    IPermissionCatalog permissionCatalog,
    ISettingsService settings,
    ILogger<MenusChannelSubscriber> logger) : IHostedService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private const string UpsertPrefix = "sf:menus/upsert/";
    private const string RemovePrefix = "sf:menus/remove/";

    private IChannelSubscription? _subscription;

    /// <summary>宿主核心页面（Web 宿主自身路由）：以 core 伪模块身份参与同步。</summary>
    private static readonly ManifestMenuItem[] CoreItems =
    [
        new() { SystemName = "core/dashboard", Title = "仪表盘", Path = "/", Icon = "dashboard", Group = "工作概览", DisplayOrder = 0 },
        new() { SystemName = "core/modules", Title = "模块管理", Path = "/modules", Icon = "modules", Permission = "Modules.Manage", Group = "工作概览", DisplayOrder = 1 },
    ];

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // 订阅时总线自动重放保留消息——各模块公告器无论先于还是晚于本订阅者启动，载荷都不会丢
        _subscription = await bus.SubscribeAsync("sf:menus/",
            (channel, message) => HandleAsync(channel, message, CancellationToken.None),
            moduleId: "menus", cancellationToken);

        try
        {
            await using var db = dbFactory();
            await db.SyncModuleMenusAsync("core", CoreItems, 0, permissionCatalog.Descriptors, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogInformation("核心菜单同步跳过（系统未安装时属正常，首装完成后自动生效）：{Message}", ex.Message);
        }
    }

    /// <summary>upsert 载荷信封：order = 公告模块的 manifest.displayOrder（决定分组头排序）。</summary>
    private sealed record SyncEnvelope(int Order, ManifestMenuItem[] Items);

    private async Task HandleAsync(string channel, string message, CancellationToken ct)
    {
        try
        {
            if (channel.StartsWith(UpsertPrefix, StringComparison.Ordinal))
            {
                if (!settings.GetBool("menus.autoSyncModuleMenus", true))
                {
                    logger.LogInformation("已禁用模块菜单自动同步（menus.autoSyncModuleMenus=false），跳过 {Channel}", channel);
                    return;
                }
                var moduleId = channel[UpsertPrefix.Length..];
                var envelope = string.IsNullOrWhiteSpace(message)
                    ? new SyncEnvelope(0, [])
                    : JsonSerializer.Deserialize<SyncEnvelope>(message, JsonOptions) ?? new SyncEnvelope(0, []);
                await using var db = dbFactory();
                await db.SyncModuleMenusAsync(moduleId, envelope.Items, envelope.Order, permissionCatalog.Descriptors, ct);
                logger.LogInformation("模块 {ModuleId} 菜单已同步（{Count} 项）", moduleId, envelope.Items.Length);
            }
            else if (channel.StartsWith(RemovePrefix, StringComparison.Ordinal))
            {
                var moduleId = channel[RemovePrefix.Length..];
                await using var db = dbFactory();
                await db.RemoveModuleMenusAsync(moduleId, ct);
                logger.LogInformation("模块 {ModuleId} 菜单已移除", moduleId);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 系统未安装等场景：菜单库不可用，订阅保持、载荷已被总线保留，首装后重放即可
            logger.LogError(ex, "菜单频道 {Channel} 载荷处理失败", channel);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        // 必须退订：订阅闭包持有本模块对象，不退订会钉住可回收 ALC
        if (_subscription is not null)
            await _subscription.DisposeAsync();
    }
}
