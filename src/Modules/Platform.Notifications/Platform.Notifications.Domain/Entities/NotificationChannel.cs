using BlazorBoilerplate.Core;

namespace Platform.Notifications.Domain;

/// <summary>通知投递渠道类型。</summary>
public enum ChannelType
{
    Email = 0,
    Sms = 1,
    Webhook = 2,
}

/// <summary>
/// 通知渠道配置聚合：定义通知向外的投递目标（邮件 / 短信 / Webhook）。
/// 渠道可启用/停用；启用状态由业务方在投递时自行判断。
/// </summary>
public sealed class NotificationChannel : ISoftDeletableEntity, IAuditableEntity
{
    /// <summary>最后修改时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset? ModifiedAtUtc { get; private set; }

    public Guid Id { get; private set; }
    /// <summary>渠道显示名（如"运维告警邮箱"）。</summary>
    public string Name { get; private set; } = "";
    /// <summary>渠道类型。</summary>
    public ChannelType Type { get; private set; }
    /// <summary>投递目标：邮箱地址 / 手机号 / Webhook URL。</summary>
    public string Target { get; private set; } = "";
    /// <summary>是否启用。</summary>
    public bool Enabled { get; private set; }
    /// <summary>创建时间（UTC）。</summary>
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


    private NotificationChannel() { }

    public static NotificationChannel Create(string name, ChannelType type, string target,
        bool enabled = true, Guid? id = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainRuleException("渠道名称不能为空。");
        if (string.IsNullOrWhiteSpace(target))
            throw new DomainRuleException("渠道投递目标不能为空。");
        if (type == ChannelType.Email && !target.Contains('@'))
            throw new DomainRuleException("邮件渠道的投递目标必须是邮箱地址。");
        if (type == ChannelType.Webhook && !Uri.TryCreate(target.Trim(), UriKind.Absolute, out _))
            throw new DomainRuleException("Webhook 渠道的投递目标必须是合法 URL。");

        return new NotificationChannel
        {
            Id = id ?? Guid.CreateVersion7(),
            Name = name.Trim(),
            Type = type,
            Target = target.Trim(),
            Enabled = enabled,
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    /// <summary>更新配置（名称 / 目标 / 启用状态）。类型创建后不可变（避免历史通知渠道语义漂移）。</summary>
    public void Update(string name, string target, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainRuleException("渠道名称不能为空。");
        if (string.IsNullOrWhiteSpace(target))
            throw new DomainRuleException("渠道投递目标不能为空。");
        if (Type == ChannelType.Email && !target.Contains('@'))
            throw new DomainRuleException("邮件渠道的投递目标必须是邮箱地址。");
        if (Type == ChannelType.Webhook && !Uri.TryCreate(target.Trim(), UriKind.Absolute, out _))
            throw new DomainRuleException("Webhook 渠道的投递目标必须是合法 URL。");

        Name = name.Trim();
        Target = target.Trim();
        Enabled = enabled;
    }
}
