using BlazorBoilerplate.Cqrs;

namespace Platform.Articles.Domain;

/// <summary>科技资讯聚合：一条已归一化的新闻条目（append-only，刷新时整体替换）。</summary>
public sealed class TechNewsItem : IAuditableEntity
{
    /// <summary>创建人（审计侦听器写入）。</summary>
    public string? CreatedBy { get; private set; }
    /// <summary>最后修改时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset? ModifiedAtUtc { get; private set; }
    /// <summary>最后修改人（审计侦听器写入）。</summary>
    public string? ModifiedBy { get; private set; }

    public Guid Id { get; private set; }
    public string Title { get; private set; } = "";
    public string Summary { get; private set; } = "";
    public string Url { get; private set; } = "";
    public string Source { get; private set; } = "";
    public string Region { get; private set; } = "";
    public string Category { get; private set; } = "";
    public DateTime PublishedAtUtc { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }

    private TechNewsItem() { }

    public static TechNewsItem Create(string title, string summary, string url, string source,
        string region, string category, DateTime publishedAtUtc, Guid? id = null)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new DomainRuleException("资讯标题不能为空。");
        if (string.IsNullOrWhiteSpace(url))
            throw new DomainRuleException("资讯链接不能为空。");

        return new TechNewsItem
        {
            Id = id ?? Guid.CreateVersion7(),
            Title = title.Trim(),
            Summary = (summary ?? "").Trim(),
            Url = url.Trim(),
            Source = string.IsNullOrWhiteSpace(source) ? "未知来源" : source.Trim(),
            Region = string.IsNullOrWhiteSpace(region) ? "国际" : region.Trim(),
            Category = string.IsNullOrWhiteSpace(category) ? "科技" : category.Trim(),
            PublishedAtUtc = publishedAtUtc,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
    }
}
