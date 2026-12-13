namespace BlazorBoilerplate.Abstractions.Notifications;

/// <summary>通知级别（契约层唯一定义，避免跨程序集枚举漂移）。</summary>
public enum NotificationLevel
{
    Info = 0,
    Success = 1,
    Warning = 2,
    Error = 3,
}

/// <summary>实时通知载荷（纯数据，无持久化语义）。</summary>
public sealed record RealtimeNotification(
    string Title,
    string Content,
    NotificationLevel Level = NotificationLevel.Info,
    string? Category = null,
    string? ActionUrl = null,
    DateTimeOffset OccurredAtUtc = default);

/// <summary>推送目标：全体在线 / 指定用户 / 指定角色。</summary>
public sealed record NotificationTargets(
    bool AllUsers = false,
    IReadOnlyList<string>? UserIds = null,
    IReadOnlyList<string>? Roles = null);
