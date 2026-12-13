using BlazorBoilerplate.Core;

namespace Platform.Localization.Domain;

/// <summary>
/// 多语言词条聚合根（融合 Smartstore LocaleStringResource + blazorboilerplate LocaleResource）。
/// 通过 <see cref="IsTouched"/> 标记人工修改，避免内置同步或模块升级覆盖已定制译文。
/// </summary>
public sealed class LocaleStringResource : AggregateRoot<Guid>, ISoftDeletableEntity, IAuditableEntity
{
    /// <summary>创建时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }

    private LocaleStringResource() { }

    /// <summary>所属语言 ID。</summary>
    public Guid LanguageId { get; private set; }

    /// <summary>归属模块标识（如 core / identity / menus / localization / settings）。</summary>
    public string ModuleId { get; private set; } = "core";

    /// <summary>资源键（点分层级，如 common.save、menu.dashboard）。</summary>
    public string ResourceName { get; private set; } = string.Empty;

    /// <summary>翻译值。</summary>
    public string ResourceValue { get; private set; } = string.Empty;

    /// <summary>是否来源于平台/模块内置词典（对应 Smartstore IsFromPlugin）。</summary>
    public bool IsFromModule { get; private set; }

    /// <summary>是否已被管理员人工修改（对应 Smartstore IsTouched / BB IsOverridden）。</summary>
    public bool IsTouched { get; private set; }

    public string UpdatedBy { get; private set; } = "system";
    public DateTimeOffset? ModifiedAtUtc { get; private set; }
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


    public static LocaleStringResource Create(
        Guid languageId,
        string? moduleId,
        string resourceName,
        string? resourceValue,
        bool isFromModule,
        bool isTouched,
        string? updatedBy = "system",
        DateTime? now = null)
    {
        var trimmedName = (resourceName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
            throw new DomainRuleException("资源键不能为空。");

        return new LocaleStringResource
        {
            Id = Guid.NewGuid(),
            LanguageId = languageId,
            ModuleId = string.IsNullOrWhiteSpace(moduleId) ? "core" : moduleId.Trim(),
            ResourceName = trimmedName,
            ResourceValue = resourceValue ?? string.Empty,
            IsFromModule = isFromModule,
            IsTouched = isTouched,
            UpdatedBy = string.IsNullOrWhiteSpace(updatedBy) ? "system" : updatedBy.Trim(),
            ModifiedAtUtc = now ?? DateTime.UtcNow
        };
    }

    public void UpdateValue(string? resourceValue, string actor, string? moduleId = null, DateTime? now = null)
    {
        if (!string.IsNullOrWhiteSpace(moduleId))
            ModuleId = moduleId.Trim();
        ResourceValue = resourceValue ?? string.Empty;
        IsTouched = true;
        UpdatedBy = string.IsNullOrWhiteSpace(actor) ? "system" : actor.Trim();
        ModifiedAtUtc = now ?? DateTime.UtcNow;
    }

    public void ResetValue(string defaultValue, string actor, DateTime? now = null)
    {
        ResourceValue = defaultValue ?? string.Empty;
        IsTouched = false;
        IsFromModule = true;
        UpdatedBy = string.IsNullOrWhiteSpace(actor) ? "system" : actor.Trim();
        ModifiedAtUtc = now ?? DateTime.UtcNow;
    }

    /// <summary>从内置/模块词典同步值；若已被人工覆盖（<see cref="IsTouched"/>）则跳过保护。</summary>
    public bool SyncFromModule(string moduleId, string resourceValue, DateTime? now = null)
    {
        if (IsTouched)
            return false;

        var normalizedModule = string.IsNullOrWhiteSpace(moduleId) ? "core" : moduleId.Trim();
        var normalizedValue = resourceValue ?? string.Empty;

        if (ResourceValue == normalizedValue &&
            string.Equals(ModuleId, normalizedModule, StringComparison.OrdinalIgnoreCase))
            return false;

        ResourceValue = normalizedValue;
        ModuleId = normalizedModule;
        IsFromModule = true;
        ModifiedAtUtc = now ?? DateTime.UtcNow;
        return true;
    }
}

