using BlazorBoilerplate.Abstractions.Organization;
using BlazorBoilerplate.Core;

namespace Module.Demo.Domain;

/// <summary>
/// 示例业务聚合根（DDD 范式参考）：
/// 演示值校验、领域行为封装、不可变审计时间戳与状态切换，以及组织数据隔离接入（IOrganizationOwned）。
/// </summary>
public sealed class DemoItem : ISoftDeletableEntity, IAuditableEntity, IOrganizationOwned
{
    public Guid Id { get; private set; }
    public string Code { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string Category { get; private set; } = "";
    public string Description { get; private set; } = "";
    public int Priority { get; private set; }
    public bool IsEnabled { get; private set; } = true;
    public string CreatedBy { get; private set; } = "";
    public DateTimeOffset CreatedAtUtc { get; private set; }
    /// <summary>数据归属组织（审计侦听器在新增时自动注入，业务代码无需赋值）。</summary>
    public Guid OrganizationId { get; private set; }
    /// <summary>最后修改人（审计侦听器写入）。</summary>
    public string? ModifiedBy { get; private set; }
    /// <summary>软删除标记（审计侦听器写入，全局查询过滤屏蔽）。</summary>
    public bool IsDeleted { get; private set; }
    /// <summary>删除时间（审计侦听器写入）。</summary>
    public DateTimeOffset? DeletedAtUtc { get; private set; }
    /// <summary>删除人（审计侦听器写入）。</summary>
    public string? DeletedBy { get; private set; }

    public DateTimeOffset? ModifiedAtUtc { get; private set; }

    private DemoItem() { }

    public static DemoItem Create(
        string code,
        string title,
        string category,
        string? description,
        int priority,
        bool isEnabled,
        string createdBy)
    {
        Validate(code, title, category);
        var now = DateTime.UtcNow;
        return new DemoItem
        {
            Id = Guid.NewGuid(),
            Code = code.Trim().ToUpperInvariant(),
            Title = title.Trim(),
            Category = category.Trim(),
            Description = (description ?? "").Trim(),
            Priority = Math.Clamp(priority, 1, 999),
            IsEnabled = isEnabled,
            CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? "system" : createdBy.Trim(),
            CreatedAtUtc = now,
            ModifiedAtUtc = now
        };
    }

    public void Update(string title, string category, string? description, int priority, bool isEnabled)
    {
        Validate(Code, title, category);
        Title = title.Trim();
        Category = category.Trim();
        Description = (description ?? "").Trim();
        Priority = Math.Clamp(priority, 1, 999);
        IsEnabled = isEnabled;
        ModifiedAtUtc = DateTimeOffset.UtcNow;
    }

    public void SetEnabled(bool enabled)
    {
        IsEnabled = enabled;
        ModifiedAtUtc = DateTimeOffset.UtcNow;
    }

    private static void Validate(string code, string title, string category)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 32)
            throw new DomainRuleException("编码不能为空且长度不能超过 32 个字符。");
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 100)
            throw new DomainRuleException("标题不能为空且长度不能超过 100 个字符。");
        if (string.IsNullOrWhiteSpace(category) || category.Trim().Length > 40)
            throw new DomainRuleException("分类不能为空且长度不能超过 40 个字符。");
    }
}

