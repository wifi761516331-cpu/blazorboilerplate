using BlazorBoilerplate.Cqrs;

namespace Platform.Notifications.Domain;

/// <summary>通知模块权限点目录（模块自治声明，宿主 IPermissionCatalog 汇总生效）。</summary>
public static class NotificationsPermissions
{
    public static readonly (string Key, string Name)[] All =
    [
        ("Notifications.Read", "查看通知"),
        ("Notifications.Create", "发送通知"),
        ("Notifications.Manage", "管理通知（标记已读 / 删除 / 渠道配置）"),
    ];
}

/// <summary>通知级别。</summary>
public enum NotificationLevel
{
    Info = 0,
    Success = 1,
    Warning = 2,
    Error = 3,
}

/// <summary>
/// 站内通知聚合：面向后台用户的消息（带已读状态）。
/// 通知可被标记已读或删除；级别决定前端展示样式。
/// </summary>
public sealed class Notification : ISoftDeletableEntity, IAuditableEntity
{
    /// <summary>最后修改时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset? ModifiedAtUtc { get; private set; }

    public Guid Id { get; private set; }
    public string Title { get; private set; } = "";
    /// <summary>正文内容。</summary>
    public string Content { get; private set; } = "";
    /// <summary>级别：Info / Success / Warning / Error。</summary>
    public NotificationLevel Level { get; private set; }
    /// <summary>来源渠道标识：Web（站内）/ Email / Sms / Webhook …</summary>
    public string Channel { get; private set; } = "Web";
    /// <summary>是否已读。</summary>
    public bool IsRead { get; private set; }
    /// <summary>已读时间（UTC，未读为 null）。</summary>
    public DateTime? ReadAt { get; private set; }
    /// <summary>创建时间（UTC，SQLite 排序兼容）。</summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }
    /// <summary>创建人（审计侦听器写入）。</summary>
    public string? CreatedBy { get; private set; }
    /// <summary>最后修改人（审计侦听器写入）。</summary>
    public string? ModifiedBy { get; private set; }
    /// <summary>软删除标记（审计侦听器写入，全局查询过滤屏蔽）。</summary>
    public bool IsDeleted { get; private set; }
    /// <summary>删除时间（审计侦听器写入）。</summary>
    public DateTimeOffset? DeletedAtUtc { get; private set; }
    /// <summary>删除人（审计侦听器写入）。</summary>
    public string? DeletedBy { get; private set; }


    private Notification() { }

    public static Notification Create(string title, string content,
        NotificationLevel level = NotificationLevel.Info, string channel = "Web", Guid? id = null)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new DomainRuleException("通知标题不能为空。");
        if (string.IsNullOrWhiteSpace(content))
            throw new DomainRuleException("通知内容不能为空。");

        return new Notification
        {
            Id = id ?? Guid.CreateVersion7(),
            Title = title.Trim(),
            Content = content.Trim(),
            Level = level,
            Channel = string.IsNullOrWhiteSpace(channel) ? "Web" : channel.Trim(),
            IsRead = false,
            ReadAt = null,
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    /// <summary>标记已读（幂等：已读通知重复标记不变化）。</summary>
    public void MarkRead()
    {
        if (IsRead) return;
        IsRead = true;
        ReadAt = DateTime.UtcNow;
    }
}
