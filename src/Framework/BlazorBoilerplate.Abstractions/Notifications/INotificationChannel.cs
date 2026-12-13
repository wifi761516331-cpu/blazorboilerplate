namespace BlazorBoilerplate.Abstractions.Notifications;

/// <summary>
/// 投递通道扩展点：实现此接口并注册，即成为一种可用通道。
/// Name 为通道唯一标识（"signalr" / "email" / "sms" / "webhook" …），全小写。
/// 通道实现可在宿主框架层，也可在任意业务模块内（模块自带通道）——契约在 Abstractions 白名单，
/// 类型身份单一，模块与宿主共享同一接口。
/// </summary>
public interface INotificationChannel
{
    string Name { get; }

    /// <summary>投递通知，返回投递数量近似值（如 SignalR 返回命中目标组数）。</summary>
    Task<int> DeliverAsync(RealtimeNotification notification, NotificationTargets targets,
        CancellationToken ct = default);
}
