using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using BlazorBoilerplate.Abstractions.Notifications;

namespace BlazorBoilerplate.NotificationDelivery;

/// <summary>
/// 内置 SignalR 投递通道：用 IHubContext 把通知实时推给在线前端。
/// 实时推送是 best-effort——无在线连接返回 0，不抛异常（离线用户靠通知模块账本兜底）。
/// </summary>
public sealed class SignalRChannel : INotificationChannel
{
    public const string ChannelName = "signalr";
    public string Name => ChannelName;

    public const string ClientMethod = "notificationReceived";

    private readonly IHubContext<NotificationHub> _hub;
    private readonly ILogger<SignalRChannel> _logger;

    public SignalRChannel(IHubContext<NotificationHub> hub, ILogger<SignalRChannel> logger)
    {
        _hub = hub;
        _logger = logger;
    }

    public async Task<int> DeliverAsync(NotificationMessage notification, NotificationTargets targets,
        CancellationToken ct = default)
    {
        var delivered = 0;

        // 全体在线
        if (targets.AllUsers)
        {
            await _hub.Clients.All.SendAsync(ClientMethod, notification, ct);
            delivered++;
        }

        // 指定用户组（user:{id} / user:{email}）
        if (targets.UserIds is { Count: > 0 })
        {
            foreach (var userId in targets.UserIds.Where(u => !string.IsNullOrWhiteSpace(u))
                         .Distinct(StringComparer.Ordinal))
            {
                try
                {
                    await _hub.Clients.Group(NotificationHub.UserGroupPrefix + userId)
                        .SendAsync(ClientMethod, notification, ct);
                    delivered++;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "SignalR 向用户组 {User} 推送通知失败", userId);
                }
            }
        }

        // 指定角色组（role:{name}）
        if (targets.Roles is { Count: > 0 })
        {
            foreach (var role in targets.Roles.Where(r => !string.IsNullOrWhiteSpace(r))
                         .Distinct(StringComparer.Ordinal))
            {
                try
                {
                    await _hub.Clients.Group(NotificationHub.RoleGroupPrefix + role)
                        .SendAsync(ClientMethod, notification, ct);
                    delivered++;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "SignalR 向角色组 {Role} 推送通知失败", role);
                }
            }
        }

        // 未指定任何目标：不推送（避免误发给全体）。发布方应显式 AllUsers / UserIds / Roles。
        return delivered;
    }
}
