namespace Platform.Notifications.Application;

/// <summary>通知 OData 查询投影 DTO。</summary>
public sealed class NotificationDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    /// <summary>级别（int：0 Info / 1 Success / 2 Warning / 3 Error）。</summary>
    public int Level { get; set; }
    public string Channel { get; set; } = "";
    public bool IsRead { get; set; }
    public DateTime? ReadAt { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>渠道 OData 查询投影 DTO。</summary>
public sealed class ChannelDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>渠道类型（int：0 Email / 1 Sms / 2 Webhook）。</summary>
    public int Type { get; set; }
    public string Target { get; set; } = "";
    public bool Enabled { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}
