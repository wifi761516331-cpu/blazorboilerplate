namespace Platform.Apps.Application;

/// <summary>个人中心应用卡片 DTO。</summary>
public sealed class OperableAppDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Icon { get; set; } = "appstore";
    public string Path { get; set; } = "#";
    public int PermissionCount { get; set; }
}
