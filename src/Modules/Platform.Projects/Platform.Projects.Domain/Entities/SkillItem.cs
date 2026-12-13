using BlazorBoilerplate.Core;

namespace Platform.Projects.Domain;

/// <summary>SkillHub 技能聚合：榜单快照，可"下载"持久化到模块库（按 score 排序展示）。</summary>
public sealed class SkillItem : ISoftDeletableEntity, IAuditableEntity
{
    /// <summary>创建时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }
    /// <summary>最后修改时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset? ModifiedAtUtc { get; private set; }

    public Guid Id { get; private set; }
    public string Slug { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string Description { get; private set; } = "";
    public string Url { get; private set; } = "";
    public string IconUrl { get; private set; } = "";
    public string Category { get; private set; } = "";
    public string Publisher { get; private set; } = "";
    public long Score { get; private set; }
    public long Downloads { get; private set; }
    public long Installs { get; private set; }
    public long Stars { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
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


    /// <summary>技能包（zip）在本模块数据目录下的相对路径；未下载包时为空。</summary>
    public string PackagePath { get; private set; } = "";

    private SkillItem() { }

    /// <summary>标记技能包已落盘。</summary>
    public void MarkPackageSaved(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            throw new DomainRuleException("技能包路径不能为空。");
        PackagePath = relativePath;
    }

    /// <summary>重新下载时刷新榜单快照元数据（保持 Id/Slug 不变，仅更新统计与展示字段）。</summary>
    public void RefreshSnapshot(string name, string description, string url, string iconUrl,
        string category, string publisher, long score, long downloads, long installs,
        long stars, DateTimeOffset updatedAtUtc)
    {
        Name = string.IsNullOrWhiteSpace(name) ? Slug : name.Trim();
        Description = (description ?? "").Trim();
        Url = url ?? "";
        IconUrl = iconUrl ?? "";
        Category = string.IsNullOrWhiteSpace(category) ? Category : category.Trim();
        Publisher = string.IsNullOrWhiteSpace(publisher) ? Publisher : publisher.Trim();
        Score = score;
        Downloads = downloads;
        Installs = installs;
        Stars = stars;
        UpdatedAtUtc = updatedAtUtc;
    }

    /// <summary>从榜单快照新建聚合（生成 GUIDv7 主键）。</summary>
    public static SkillItem Create(string slug, string name, string description, string url,
        string iconUrl, string category, string publisher, long score, long downloads,
        long installs, long stars, DateTimeOffset updatedAtUtc) =>
        Create(Guid.CreateVersion7(), slug, name, description, url, iconUrl, category,
            publisher, score, downloads, installs, stars, updatedAtUtc);

    /// <summary>以持久化 Id 重建聚合（仓储反序列化/幂等导入）。</summary>
    public static SkillItem Create(Guid id, string slug, string name, string description, string url,
        string iconUrl, string category, string publisher, long score, long downloads,
        long installs, long stars, DateTimeOffset updatedAtUtc)
    {
        if (id == Guid.Empty)
            throw new DomainRuleException("技能主键不能为空。");
        if (string.IsNullOrWhiteSpace(slug))
            throw new DomainRuleException("技能标识不能为空。");

        return new SkillItem
        {
            Id = id,
            Slug = slug.Trim(),
            Name = string.IsNullOrWhiteSpace(name) ? slug.Trim() : name.Trim(),
            Description = (description ?? "").Trim(),
            Url = url ?? "",
            IconUrl = iconUrl ?? "",
            Category = string.IsNullOrWhiteSpace(category) ? "AI 技能" : category.Trim(),
            Publisher = string.IsNullOrWhiteSpace(publisher) ? "社区" : publisher.Trim(),
            Score = score,
            Downloads = downloads,
            Installs = installs,
            Stars = stars,
            UpdatedAtUtc = updatedAtUtc
        };
    }
}
