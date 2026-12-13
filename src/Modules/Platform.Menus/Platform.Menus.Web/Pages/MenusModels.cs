namespace Platform.Menus.Web.Pages;

/// <summary>前端自有模型（BB 双端范式：不引用后端程序集，JSON camelCase）。</summary>
public sealed class MenuDto
{
    public Guid Id { get; set; }
    public string SystemName { get; set; } = "";
    public string Title { get; set; } = "";
    public string Template { get; set; } = "";
    public bool IsSystemMenu { get; set; }
    public bool Published { get; set; }
    public int DisplayOrder { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public int ItemCount { get; set; }
}

public sealed class MenuItemDto
{
    public Guid Id { get; set; }
    public Guid MenuId { get; set; }
    /// <summary>父菜单项 Id（null = 根节点）。</summary>
    public Guid? ParentItemId { get; set; }
    public string Title { get; set; } = "";
    /// <summary>链接类型（int：0 路由 / 1 外部 URL）。</summary>
    public int LinkType { get; set; }
    public string LinkTarget { get; set; } = "";
    public string Icon { get; set; } = "";
    public string Permission { get; set; } = "";
    public int DisplayOrder { get; set; }
    public bool Published { get; set; }
    public bool ShowExpanded { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}
