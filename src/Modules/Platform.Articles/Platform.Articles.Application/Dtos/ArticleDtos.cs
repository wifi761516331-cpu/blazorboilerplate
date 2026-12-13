namespace Platform.Articles.Application;

/// <summary>个人中心文章 Tab 消费的资讯 DTO。</summary>
public sealed class TechNewsDto
{
    public Guid Id { get; set; }
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Url { get; set; } = "";
    public string Source { get; set; } = "";
    public string Region { get; set; } = "";
    public string Category { get; set; } = "";
    public DateTime PublishedAtUtc { get; set; }
}
