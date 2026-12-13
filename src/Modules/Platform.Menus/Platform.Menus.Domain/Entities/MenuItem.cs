using BlazorBoilerplate.Core;

namespace Platform.Menus.Domain;

/// <summary>
/// 菜单项聚合（Smartstore MenuItemEntity 精简版）：
/// 以 ParentItemId 表达树形（null = 根节点，无外键策略，完整性由服务层保证）；
/// 链接二选一：应用内路由（Route，以 / 开头）或外部 URL（http/https）。
/// </summary>
public sealed class MenuItem : AggregateRoot<Guid>, ISoftDeletableEntity, IAuditableEntity
{
    /// <summary>最后修改时间（UTC，审计侦听器写入）。</summary>
    public DateTimeOffset? ModifiedAtUtc { get; private set; }

    /// <summary>所属菜单 Id。</summary>
    public Guid MenuId { get; private set; }

    /// <summary>父菜单项 Id（null = 根节点）。</summary>
    public Guid? ParentItemId { get; private set; }

    /// <summary>菜单项标题。</summary>
    public string Title { get; private set; } = "";

    /// <summary>
    /// 项级系统名（模块菜单贡献的稳定标识，如 "identity/users"）：
    /// 模块自动注入菜单的同步 upsert 锚点；手工创建的项为空。
    /// </summary>
    public string SystemName { get; private set; } = "";

    /// <summary>链接类型。</summary>
    public MenuItemLinkType LinkType { get; private set; } = MenuItemLinkType.Route;

    /// <summary>链接目标：路由路径（以 / 开头）或外部 URL；Header 类型为空。</summary>
    public string LinkTarget { get; private set; } = "";

    /// <summary>图标名（Bootstrap Icons，如 "bi-list"，可空）。</summary>
    public string Icon { get; private set; } = "";

    /// <summary>可见所需权限码（空 = 登录即可见；渲染端按用户权限过滤，不做服务端硬校验）。</summary>
    public string Permission { get; private set; } = "";

    /// <summary>同级排序（小在前）。</summary>
    public int DisplayOrder { get; private set; }

    /// <summary>是否启用。</summary>
    public bool Published { get; private set; } = true;

    /// <summary>有子项时默认展开。</summary>
    public bool ShowExpanded { get; private set; }

    /// <summary>创建时间（UTC）。</summary>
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


    private MenuItem() { }

    public static MenuItem Create(Guid menuId, Guid? parentItemId, string title,
        MenuItemLinkType linkType, string linkTarget, string icon = "",
        int displayOrder = 0, bool published = true, bool showExpanded = false, Guid? id = null,
        string systemName = "", string permission = "")
    {
        ValidateLink(linkType, linkTarget);
        if (string.IsNullOrWhiteSpace(title))
            throw new DomainRuleException("菜单项标题不能为空。");
        if (parentItemId == menuId)
            throw new DomainRuleException("菜单项不能以自身为父级。");

        return new MenuItem
        {
            Id = id ?? Guid.CreateVersion7(),
            MenuId = menuId,
            ParentItemId = parentItemId,
            Title = title.Trim(),
            SystemName = (systemName ?? "").Trim(),
            LinkType = linkType,
            LinkTarget = (linkTarget ?? "").Trim(),
            Icon = (icon ?? "").Trim(),
            Permission = (permission ?? "").Trim(),
            DisplayOrder = displayOrder,
            Published = published,
            ShowExpanded = showExpanded,
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    /// <summary>更新可编辑字段（MenuId / ParentItemId / SystemName 不走本方法，树的调整由移动/重挂语义处理）。</summary>
    public void Update(string title, MenuItemLinkType linkType, string linkTarget,
        string icon, int displayOrder, bool published, bool showExpanded, string permission = "")
    {
        ValidateLink(linkType, linkTarget);
        if (string.IsNullOrWhiteSpace(title))
            throw new DomainRuleException("菜单项标题不能为空。");

        Title = title.Trim();
        LinkType = linkType;
        LinkTarget = (linkTarget ?? "").Trim();
        Icon = (icon ?? "").Trim();
        Permission = (permission ?? "").Trim();
        DisplayOrder = displayOrder;
        Published = published;
        ShowExpanded = showExpanded;
    }

    /// <summary>模块菜单频道同步更新（保留 ShowExpanded，允许分组调整 ParentItemId）。</summary>
    public void SyncFromModule(Guid? parentItemId, string title, MenuItemLinkType linkType,
        string linkTarget, string icon, string permission, int displayOrder, bool published)
    {
        ValidateLink(linkType, linkTarget);
        if (string.IsNullOrWhiteSpace(title))
            throw new DomainRuleException("菜单项标题不能为空。");

        ParentItemId = parentItemId;
        Title = title.Trim();
        LinkType = linkType;
        LinkTarget = (linkTarget ?? "").Trim();
        Icon = (icon ?? "").Trim();
        Permission = (permission ?? "").Trim();
        DisplayOrder = displayOrder;
        Published = published;
    }

    /// <summary>调整同级排序值（由同级上下移动语义调用）。</summary>
    public void SetDisplayOrder(int displayOrder) => DisplayOrder = displayOrder;

    private static void ValidateLink(MenuItemLinkType linkType, string linkTarget)
    {
        if (linkType is MenuItemLinkType.Header or MenuItemLinkType.Button)
            return; // 分组标题与按钮权限节点无链接

        if (string.IsNullOrWhiteSpace(linkTarget))
            throw new DomainRuleException("菜单项链接目标不能为空。");

        if (linkType == MenuItemLinkType.Route && !linkTarget.StartsWith('/'))
            throw new DomainRuleException("应用内路由必须以 / 开头。");
        if (linkType == MenuItemLinkType.Url
            && !linkTarget.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !linkTarget.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            throw new DomainRuleException("外部链接必须是 http(s):// 开头的 URL。");
    }
}
