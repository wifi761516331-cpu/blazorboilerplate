using BlazorBoilerplate.Cqrs;

namespace Platform.Settings.Domain;

/// <summary>
/// 设置聚合根：以 Key 为聚合标识，值变更受聚合管束（触发域事件）。
/// 持久化直接通过 PlatformDbContext.Settings 映射到数据库。
/// </summary>
public sealed class Setting : AggregateRoot<string>, IAuditableEntity
{
    /// <summary>创建时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }
    /// <summary>创建人（审计侦听器写入）。</summary>
    public string? CreatedBy { get; private set; }
    /// <summary>最后修改时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset? ModifiedAtUtc { get; private set; }
    /// <summary>最后修改人（审计侦听器写入）。</summary>
    public string? ModifiedBy { get; private set; }

    private Setting() { }

    private Setting(string key, string value)
    {
        Id = key;
        Value = value;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>设置值（JSON 文本）。</summary>
    public string Value { get; private set; } = "";

    /// <summary>最近更新时间。</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>新建设置项。</summary>
    public static Setting Create(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("设置键不能为空", nameof(key));

        var entry = new Setting(key.Trim(), value ?? "");
        entry.Raise(new SettingUpdated(entry.Id, entry.Value));
        return entry;
    }

    /// <summary>更新值（无变化时为幂等空操作，不抛事件）。</summary>
    public void UpdateValue(string newValue)
    {
        if (Value == newValue)
            return;

        Value = newValue;
        UpdatedAt = DateTimeOffset.UtcNow;
        Raise(new SettingUpdated(Id, Value));
    }
}
