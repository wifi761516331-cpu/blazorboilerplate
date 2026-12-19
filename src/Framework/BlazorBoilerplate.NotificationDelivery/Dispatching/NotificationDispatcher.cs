using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using BlazorBoilerplate.Abstractions.Notifications;

namespace BlazorBoilerplate.NotificationDelivery;

/// <summary>
/// 通知路由器（实现发布门面 INotificationNotifier）：每次推送从注册表读当前通道快照，
/// 支持模块运行中动态注册 / 卸载摘除，无需重建路由器。
/// - 未指定通道 → options.DefaultChannels（默认 ["signalr"]）
/// - 指定通道未注册 → 记 warning 跳过（不抛错，兼容"模块通道尚未加载"）
/// - 单通道失败 → 隔离，不影响其它通道（best-effort）
/// </summary>
public sealed class NotificationDispatcher : INotificationNotifier
{
    private readonly NotificationChannelRegistry _registry;
    private readonly NotificationDeliveryOptions _options;
    private readonly ILogger<NotificationDispatcher> _logger;

    public NotificationDispatcher(
        NotificationChannelRegistry registry,
        IOptions<NotificationDeliveryOptions> options,
        ILogger<NotificationDispatcher> logger)
    {
        _registry = registry;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<int> NotifyAsync(NotificationMessage notification, NotificationTargets targets,
        IReadOnlyList<string>? channels = null, CancellationToken ct = default)
    {
        IReadOnlyList<string> names = channels is { Count: > 0 }
            ? channels
            : _options.DefaultChannels;

        if (names.Count == 0)
        {
            _logger.LogWarning("实时通知未指定通道且无默认通道，忽略本次推送：{Title}", notification.Title);
            return 0;
        }

        var total = 0;
        foreach (var name in names)
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            var channel = _registry.Resolve(name);
            if (channel is null)
            {
                _logger.LogWarning("投递通道 {Channel} 未注册，跳过（标题：{Title}）", name, notification.Title);
                continue;
            }
            try
            {
                total += await channel.DeliverAsync(notification, targets, ct);
            }
            catch (Exception ex)
            {
                // 单通道失败不影响其它通道：实时推送是 best-effort 增强
                _logger.LogWarning(ex, "投递通道 {Channel} 推送失败（标题：{Title}），已隔离", name, notification.Title);
            }
        }
        return total;
    }
}
