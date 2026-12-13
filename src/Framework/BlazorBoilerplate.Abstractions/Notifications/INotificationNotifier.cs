namespace BlazorBoilerplate.Abstractions.Notifications;

/// <summary>
/// 发布门面：发布方唯一依赖，按通道名路由到已注册通道。
/// 任何模块注入此单例即可推送实时通知，零依赖通知模块、零 SignalR 代码。
/// </summary>
public interface INotificationNotifier
{
    /// <param name="channels">指定通道名；null/空 = 使用默认通道（配置 DefaultChannels）。</param>
    /// <returns>各通道投递数之和（近似值）。</returns>
    Task<int> NotifyAsync(RealtimeNotification notification, NotificationTargets targets,
        IReadOnlyList<string>? channels = null, CancellationToken ct = default);
}
