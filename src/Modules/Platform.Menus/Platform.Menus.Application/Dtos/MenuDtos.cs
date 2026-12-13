namespace Platform.Menus.Application;

/// <summary>菜单 OData 查询投影 DTO（含项数，Join 子查询手写投影）。</summary>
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
    /// <summary>菜单项总数（含停用）。</summary>
    public int ItemCount { get; set; }
}

/// <summary>菜单项 OData 查询投影 DTO（Mapster ProjectToType 惯例映射）。</summary>
public sealed class MenuItemDto
{
    public Guid Id { get; set; }
    public Guid MenuId { get; set; }
    /// <summary>父菜单项 Id（null = 根节点）。</summary>
    public Guid? ParentItemId { get; set; }
    public string Title { get; set; } = "";
    /// <summary>项级系统名（模块贡献同步锚点；手工项为空）。</summary>
    public string SystemName { get; set; } = "";
    /// <summary>链接类型（int：0 Route / 1 Url / 2 Header）。</summary>
    public int LinkType { get; set; }
    public string LinkTarget { get; set; } = "";
    public string Icon { get; set; } = "";
    /// <summary>可见所需权限码（空 = 登录即可见）。</summary>
    public string Permission { get; set; } = "";
    public int DisplayOrder { get; set; }
    public bool Published { get; set; }
    public bool ShowExpanded { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>侧边栏菜单项渲染 DTO（保留 int LinkType 线格式）。</summary>
public sealed class SidebarMenuItemDto
{
    public Guid Id { get; set; }
    public Guid? ParentItemId { get; set; }
    public string Title { get; set; } = "";
    public string SystemName { get; set; } = "";
    public int LinkType { get; set; }
    public string LinkTarget { get; set; } = "";
    public string Icon { get; set; } = "";
    public string Permission { get; set; } = "";
    public int DisplayOrder { get; set; }
    public bool Published { get; set; }
    public bool ShowExpanded { get; set; }
}
