using BlazorBoilerplate.Cqrs;

namespace Platform.Localization.Domain;

/// <summary>
/// 系统语言配置聚合根（融合 Smartstore Language + blazorboilerplate Language）。
/// 基准回退语言（en-US）受系统保护：不可删除、不可禁用；默认语言不可删除。
/// </summary>
public sealed class Language : AggregateRoot<Guid>, ISoftDeletableEntity, IAuditableEntity
{
    public const string FallbackCulture = "en-US";
    public const string DefaultSeedCulture = "zh-CN";

    private Language() { }

    /// <summary>标准区域文化代码（如 zh-CN、en-US、ja-JP、ar-SA），全局唯一。</summary>
    public string Culture { get; private set; } = string.Empty;

    /// <summary>语言英文名称（如 Chinese (Simplified)、English (United States)）。</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>本地展示名称（如 简体中文、English、日本語）。</summary>
    public string DisplayName { get; private set; } = string.Empty;

    /// <summary>2 位 SEO 路径码（参考 Smartstore UniqueSeoCode，如 zh / en / ja）。</summary>
    public string UniqueSeoCode { get; private set; } = string.Empty;

    /// <summary>ISO 3166-1 alpha-2 国旗代码（如 CN / US / JP / SA），用于前端展示。</summary>
    public string FlagCode { get; private set; } = string.Empty;

    /// <summary>是否从右到左排版（RTL，如阿拉伯语 ar-SA）。</summary>
    public bool Rtl { get; private set; }

    /// <summary>是否为系统默认语言（全局有且仅有一条为 true）。</summary>
    public bool IsDefault { get; private set; }

    /// <summary>是否启用（对应 Smartstore Published / BB IsEnabled）。</summary>
    public bool Published { get; private set; } = true;

    /// <summary>展示排序（升序）。</summary>
    public int DisplayOrder { get; private set; }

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

    public DateTimeOffset? ModifiedAtUtc { get; private set; }

    public static Language Create(
        string culture,
        string? name,
        string? displayName,
        string? uniqueSeoCode,
        string? flagCode,
        bool rtl,
        bool isDefault,
        bool published,
        int displayOrder,
        DateTime? now = null)
    {
        var normalizedCulture = (culture ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(normalizedCulture))
            throw new DomainRuleException("区域文化代码（如 zh-CN / ja-JP）不能为空。");

        var seo = string.IsNullOrWhiteSpace(uniqueSeoCode)
            ? normalizedCulture.Split('-')[0].ToLowerInvariant()
            : uniqueSeoCode.Trim().ToLowerInvariant();
        var flag = string.IsNullOrWhiteSpace(flagCode)
            ? (normalizedCulture.Contains('-') ? normalizedCulture.Split('-')[1].ToUpperInvariant() : seo.ToUpperInvariant())
            : flagCode.Trim().ToUpperInvariant();
        var timestamp = now ?? DateTime.UtcNow;

        return new Language
        {
            Id = Guid.NewGuid(),
            Culture = normalizedCulture,
            Name = string.IsNullOrWhiteSpace(name) ? normalizedCulture : name.Trim(),
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? normalizedCulture : displayName.Trim(),
            UniqueSeoCode = seo,
            FlagCode = flag,
            Rtl = rtl,
            IsDefault = isDefault,
            Published = isDefault || published,
            DisplayOrder = displayOrder,
            CreatedAtUtc = timestamp,
            ModifiedAtUtc = timestamp
        };
    }

    public void Update(
        string? name,
        string? displayName,
        string? uniqueSeoCode,
        string? flagCode,
        bool rtl,
        bool isDefault,
        bool published,
        int displayOrder,
        DateTime? now = null)
    {
        var effectivePublished = isDefault && !IsDefault ? true : published;

        if (string.Equals(Culture, FallbackCulture, StringComparison.OrdinalIgnoreCase) && !effectivePublished)
            throw new DomainRuleException($"系统基准回退语言 {FallbackCulture} 不可禁用。");

        if (IsDefault && !effectivePublished)
            throw new DomainRuleException("当前默认语言不可禁用，请先将其他语言设为默认。");

        if (IsDefault && !isDefault)
            throw new DomainRuleException("系统必须保留至少一个默认语言，请直接将目标语言设为默认。");

        if (!string.IsNullOrWhiteSpace(name))
            Name = name.Trim();
        if (!string.IsNullOrWhiteSpace(displayName))
            DisplayName = displayName.Trim();
        if (!string.IsNullOrWhiteSpace(uniqueSeoCode))
            UniqueSeoCode = uniqueSeoCode.Trim().ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(flagCode))
            FlagCode = flagCode.Trim().ToUpperInvariant();

        Rtl = rtl;
        IsDefault = isDefault;
        Published = effectivePublished;
        DisplayOrder = displayOrder;
        ModifiedAtUtc = now ?? DateTime.UtcNow;
    }

    public void SetDefault(bool isDefault, DateTime? now = null)
    {
        IsDefault = isDefault;
        if (isDefault)
            Published = true;
        ModifiedAtUtc = now ?? DateTime.UtcNow;
    }

    public void EnsureCanDelete()
    {
        if (string.Equals(Culture, FallbackCulture, StringComparison.OrdinalIgnoreCase))
            throw new DomainRuleException($"系统基准回退语言 {FallbackCulture} 不可删除。");

        if (IsDefault)
            throw new DomainRuleException("当前默认语言不可删除，请先切换默认语言。");
    }
}

