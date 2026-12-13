using Microsoft.Extensions.Logging;
using Platform.Settings.Domain;
using BlazorBoilerplate.Core;
using BlazorBoilerplate.Persistence;

namespace Platform.Settings.Application;

/// <summary>
/// 域事件订阅者：设置更新 → 失效 ISettingsService 内存缓存。
/// 演示域事件扇出：未来审计日志等订阅者并行加入，无需改动命令处理器。
/// </summary>
public sealed class InvalidateSettingCacheOnUpdated(
    ISettingsService settings,
    ILogger<InvalidateSettingCacheOnUpdated> logger)
    : IDomainEventHandler<SettingUpdated>
{
    public Task HandleAsync(SettingUpdated domainEvent, CancellationToken ct = default)
    {
        settings.Invalidate(domainEvent.Key);
        logger.LogDebug("设置 {Key} 已更新，缓存已失效", domainEvent.Key);
        return Task.CompletedTask;
    }
}
