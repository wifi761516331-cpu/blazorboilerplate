namespace Platform.Projects.Application;

/// <summary>个人中心项目 Tab 消费的技能 DTO。</summary>
public sealed class SkillItemDto
{
    public string Slug { get; set; } = "";

    /// <summary>发布者 handle（namespace）；slug 不唯一，详情页路由与下载消歧都依赖它。</summary>
    public string Handle { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Url { get; set; } = "";
    public string IconUrl { get; set; } = "";
    public string Category { get; set; } = "";
    public string Publisher { get; set; } = "";
    public long Score { get; set; }
    public long Downloads { get; set; }
    public long Installs { get; set; }
    public long Stars { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
